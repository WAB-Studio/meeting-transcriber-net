using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio;

public enum PauseMark
{
    Paused = 1,

    Resumed = 2,
}

public sealed record PauseLine(PauseMark Kind, long At, UtcTimestamp When);

public static class RecordingPauses
{
    public const string FileName = RecordingFiles.Pauses;

    private static readonly Lock Appending = new();

    public static FileInfo In(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }

    public static void Append(DirectoryInfo folder, PauseLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var file = In(folder);
        var kind = line.Kind.ToString().ToLowerInvariant();
        var bytes = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new Stored(kind, line.At, line.When.ToStorage())) + Environment.NewLine);

        try
        {
            lock (Appending)
            {
                using var stream = new FileStream(
                    file.FullName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

                var written = new byte[stream.Length];
                stream.ReadExactly(written);
                var kept = Array.LastIndexOf(written, (byte)'\n') + 1;
                stream.SetLength(kept);
                stream.Position = kept;

                stream.Write(bytes);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' could not be written, so the meeting was not {kind}: {refused.Message}",
                refused);
        }
    }

    public static IReadOnlyList<(long From, long? To)> Stretches(DirectoryInfo folder)
    {
        var file = In(folder);
        if (!file.Exists)
        {
            return [];
        }

        string written;
        try
        {
            using var stream = SpoolChanges.Reading(file);
            using var reading = new StreamReader(stream);
            written = reading.ReadToEnd();
        }
        catch (Exception held)
            when (held is IOException or UnauthorizedAccessException
                && held is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' could not be read, so which stretches of the recording in "
                + $"'{folder.FullName}' were paused is not known: {held.Message}",
                held);
        }

        var lines = written.Split('\n').Select(line => line.Trim('\r')).Where(line => line.Length > 0).ToArray();
        var mayBeTorn = !written.EndsWith('\n');

        var stretches = new List<(long From, long? To)>();
        long? since = null;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = Read(file, lines[index], isLast: mayBeTorn && index == lines.Length - 1);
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

    private static PauseLine? Read(FileInfo file, string line, bool isLast)
    {
        Stored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Stored>(line);
        }
        catch (JsonException) when (isLast)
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
