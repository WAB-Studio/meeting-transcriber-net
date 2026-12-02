using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Spool;

public enum PauseMark
{
    Paused = 1,

    Resumed = 2,
}

// At is on the QPC clock WASAPI stamps every packet with, which is what cuts the audio; When is
// the same moment for a person and cuts nothing.
public sealed record PauseLine(PauseMark Kind, long At, UtcTimestamp When);

// A pause keeps spooling silent blocks, so the blocks cannot say which stretches were paused:
// pauses.jsonl does, one line per change, under the same append rules as SpoolChanges.
public static class RecordingPauses
{
    public const string FileName = RecordingFiles.Pauses;

    private static readonly Lock Appending = new();

    public static FileInfo In(DirectoryInfo folder) => new(Path.Combine(folder.FullName, FileName));

    public static void Append(DirectoryInfo folder, PauseLine line)
    {
        var file = In(folder);
        var kind = line.Kind.ToString().ToLowerInvariant();
        var bytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new Stored(kind, line.At, line.When.ToString())) + Environment.NewLine);

        try
        {
            lock (Appending)
            {
                using var stream = new FileStream(
                    file.FullName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

                SpoolChanges.CutTornLine(stream);
                stream.Write(bytes);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            // The pause has not happened: a meeting that went quiet with no line saying so keeps the silence.
            throw new AudioCaptureException(
                $"'{file.FullName}' could not be written, so the meeting was not {kind}: {refused.Message}",
                refused);
        }
    }

    // From each pause to its resume, or to the end when it never resumed. A resume with nothing
    // paused, or a second pause, is not what this application writes and is ignored.
    public static IReadOnlyList<(long From, long? To)> Stretches(DirectoryInfo folder)
    {
        var file = In(folder);
        if (!file.Exists)
        {
            return [];
        }

        var stretches = new List<(long From, long? To)>();
        long? since = null;
        foreach (var (text, mayBeTorn) in SpoolChanges.ReadLines(
            file, $"which stretches of the recording in '{folder.FullName}' were paused"))
        {
            var line = Read(file, text, mayBeTorn);
            switch (line?.Kind)
            {
                case PauseMark.Paused when since is null:
                    since = line.At;
                    break;
                case PauseMark.Resumed when since is { } from:
                    stretches.Add((from, line.At));
                    since = null;
                    break;
            }
        }

        if (since is { } open)
        {
            stretches.Add((open, null));
        }

        return stretches;
    }

    private static PauseLine? Read(FileInfo file, string line, bool mayBeTorn)
    {
        Stored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(line);
        }
        catch (JsonException) when (mayBeTorn)
        {
            return null;
        }
        catch (JsonException malformed)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' has a line that does not read as JSON, so which stretches of the "
                + $"recording were paused cannot be trusted: {malformed.Message}");
        }

        if (stored is null)
        {
            return null;
        }

        try
        {
            var kind = stored.Kind switch
            {
                "paused" => PauseMark.Paused,
                "resumed" => PauseMark.Resumed,
                _ => throw new FormatException($"'{stored.Kind}' is not a pause or a resume."),
            };

            return new PauseLine(
                kind,
                stored.At ?? throw new FormatException("A line names no instant."),
                UtcTimestamp.Parse(stored.When ?? throw new FormatException("A line names no time.")));
        }
        catch (Exception rejected) when (rejected is ArgumentException or FormatException)
        {
            throw new AudioCaptureException($"'{file.FullName}' has a line this build cannot read: {rejected.Message}");
        }
    }

    private sealed record Stored(
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("at")] long? At,
        [property: JsonPropertyName("when")] string? When);
}
