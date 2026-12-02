using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Spool;

public sealed record SourceChanged(
    UtcTimestamp At,
    AudioChannel Channel,
    string Heard,
    string WasHearing,
    string? DeviceId = null,
    CaptureMode? Mode = null);

// One JSON line per channel move, appended before the move happens and never rewritten. A line
// a crash tore in half is cut off before the next append, and ignored when it is the last one read.
public static class SpoolChanges
{
    public const string FileName = RecordingFiles.Changes;

    private static readonly JsonSerializerOptions OneLine = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly Lock Appending = new();

    public static FileInfo In(DirectoryInfo folder) => new(Path.Combine(folder.FullName, FileName));

    public static void Append(DirectoryInfo folder, SourceChanged change)
    {
        var file = In(folder);
        var line = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(Stored(change), OneLine) + Environment.NewLine);

        try
        {
            lock (Appending)
            {
                using var stream = new FileStream(
                    file.FullName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

                CutTornLine(stream);
                stream.Write(line);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            // Nothing moves before its folder says so: a line naming a move that never happened
            // would send whoever recovers the folder looking for audio in a file that never held it.
            throw new AudioCaptureException(
                $"The {change.Channel} channel is still recording '{change.WasHearing}': "
                + $"'{file.FullName}' could not be written, and nothing moves before its folder "
                + $"has said so: {refused.Message}",
                refused);
        }
    }

    internal static void CutTornLine(FileStream stream)
    {
        var written = new byte[stream.Length];
        stream.ReadExactly(written);

        var kept = Array.LastIndexOf(written, (byte)'\n') + 1;
        stream.SetLength(kept);
        stream.Position = kept;
    }

    public static IReadOnlyList<SourceChanged> Find(DirectoryInfo folder)
    {
        var file = In(folder);
        if (!file.Exists)
        {
            return [];
        }

        var lines = ReadLines(file, $"what the recording in '{folder.FullName}' changed while it was running");

        return [.. lines.Select(line => Read(file, line.Text, line.MayBeTorn)).OfType<SourceChanged>()];
    }

    internal static IReadOnlyList<(string Text, bool MayBeTorn)> ReadLines(FileInfo file, string whatIsNotKnown)
    {
        string written;
        try
        {
            // Shared for writing: the capture may be appending while a listing reads.
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reading = new StreamReader(stream);
            written = reading.ReadToEnd();
        }
        catch (Exception held)
            when (held is IOException or UnauthorizedAccessException
                && held is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' could not be read, so {whatIsNotKnown} is not known: {held.Message}",
                held);
        }

        var lines = written.Split('\n').Select(line => line.Trim('\r')).Where(line => line.Length > 0).ToArray();
        var lastIsTorn = !written.EndsWith('\n');

        return [.. lines.Select((line, index) => (line, lastIsTorn && index == lines.Length - 1))];
    }

    private static SourceChanged? Read(FileInfo file, string line, bool mayBeTorn)
    {
        Change? change;
        try
        {
            change = JsonSerializer.Deserialize<Change>(line, OneLine);
        }
        catch (JsonException) when (mayBeTorn)
        {
            return null;
        }
        catch (JsonException malformed)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' has a line that does not read as JSON, so what it says about "
                + $"the recording beside it cannot be trusted: {malformed.Message}");
        }

        if (change is null)
        {
            return null;
        }

        try
        {
            return Sound(
                file,
                new SourceChanged(
                    UtcTimestamp.Parse(Required(file, "at", change.At)),
                    CapturedAudio.ChannelAt(
                        change.Channel ?? throw new AudioContractException("A change names no channel.")),
                    Required(file, "heard", change.Heard),
                    Required(file, "was_hearing", change.WasHearing),
                    change.DeviceId,
                    change.Mode is null ? null : CaptureModeExtensions.FromWireName(change.Mode)));
        }
        catch (Exception rejected)
            when (rejected is AudioContractException or ArgumentException or FormatException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' has a change this build cannot read: {rejected.Message}");
        }
    }

    // A move of channel 0 says what it is obtained as and names no device; a move of channel 1 is
    // the other way round.
    private static SourceChanged Sound(FileInfo file, SourceChanged change)
    {
        var loopback = change.Channel == AudioChannel.Loopback;
        if (loopback ? change.DeviceId is not null || change.Mode is null : change.Mode is not null)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' has a move of the {change.Channel} channel that says "
                + (loopback ? "a device fed it, or not whether it is one program or the whole machine."
                    : "how channel 0 is obtained, which a microphone is not."));
        }

        return change;
    }

    private static string Required(FileInfo file, string field, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new AudioCaptureException(
                $"'{file.FullName}' says nothing under '{field}', so it does not say what changed.")
            : value;

    private static Change Stored(SourceChanged change) => new(
        change.At.ToString(),
        CapturedAudio.IndexOf(change.Channel),
        change.Heard,
        change.WasHearing,
        change.DeviceId,
        change.Mode?.ToWireName());

    private sealed record Change(
        [property: JsonPropertyName("at")] string? At,
        [property: JsonPropertyName("channel")] int? Channel,
        [property: JsonPropertyName("heard")] string? Heard,
        [property: JsonPropertyName("was_hearing")] string? WasHearing,
        [property: JsonPropertyName("device")] string? DeviceId,
        [property: JsonPropertyName("mode")] string? Mode);
}
