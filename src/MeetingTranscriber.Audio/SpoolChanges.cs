using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio;

public sealed record SourceChanged(
    UtcTimestamp At,
    AudioChannel Channel,
    string Heard,
    string WasHearing,
    string? DeviceId = null,
    CaptureMode? Mode = null);

public static class SpoolChanges
{
    public const string FileName = RecordingFiles.Changes;

    private static readonly JsonSerializerOptions OneLine = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly Lock Appending = new();

    public static FileInfo In(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        return new FileInfo(Path.Combine(folder.FullName, FileName));
    }

    public static FileStream Reading(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        return new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    public static void Append(DirectoryInfo folder, SourceChanged change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var file = In(folder);
        Sound(file, change);

        var line = Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(Stored(change), OneLine) + Environment.NewLine);

        try
        {
            lock (Appending)
            {
                using var stream = new FileStream(
                    file.FullName, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

                Settle(stream);
                stream.Write(line);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"The {change.Channel} channel is still recording '{change.WasHearing}': "
                + $"'{file.FullName}' could not be written, and nothing moves before its folder "
                + $"has said so, because a folder naming a move that did not happen would tell "
                + $"whoever found it that '{change.Heard}' is in a file that never held it: "
                + $"{refused.Message}",
                refused);
        }
    }

    private static void Settle(FileStream stream)
    {
        var written = new byte[stream.Length];
        stream.ReadExactly(written);

        var lastBreak = Array.LastIndexOf(written, (byte)'\n');
        if (lastBreak + 1 == written.Length)
        {
            return;
        }

        stream.SetLength(lastBreak + 1);
        stream.Position = stream.Length;
    }

    public static IReadOnlyList<SourceChanged> Find(DirectoryInfo folder)
    {
        var file = In(folder);
        if (!file.Exists)
        {
            return [];
        }

        string written;
        try
        {
            using var stream = Reading(file);
            using var reading = new StreamReader(stream);
            written = reading.ReadToEnd();
        }
        catch (Exception held)
            when (held is IOException or UnauthorizedAccessException
                && held is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' could not be read, so what the recording in "
                + $"'{folder.FullName}' changed while it was running is not known: {held.Message}",
                held);
        }

        var lines = written
            .Split('\n')
            .Select(line => line.Trim('\r'))
            .Where(line => line.Length > 0)
            .ToArray();

        var mayBeTorn = !written.EndsWith('\n');

        var changes = new List<SourceChanged>(lines.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            var change = Read(file, lines[index], isLast: mayBeTorn && index == lines.Length - 1);
            if (change is not null)
            {
                changes.Add(change);
            }
        }

        return changes;
    }

    private static SourceChanged? Read(FileInfo file, string line, bool isLast)
    {
        Change? change;
        try
        {
            change = JsonSerializer.Deserialize<Change>(line, OneLine);
        }
        catch (JsonException torn) when (isLast)
        {
            _ = torn;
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

    private static SourceChanged Sound(FileInfo file, SourceChanged change)
    {
        if (change.Channel == AudioChannel.Loopback && change.DeviceId is not null)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' says the {AudioChannel.Loopback} channel moved onto device "
                + $"'{change.DeviceId}', and no device ever feeds it: what it holds is one "
                + "program's audio or everything the machine plays, and neither is an endpoint.");
        }

        if (change.Channel == AudioChannel.Loopback && change.Mode is null)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' says the {AudioChannel.Loopback} channel moved and not what it is "
                + "obtained as from then on — one program, or everything the machine plays — which is "
                + "the one thing a move of that channel has to say.");
        }

        if (change.Channel == AudioChannel.Microphone && change.Mode is { } mode)
        {
            throw new AudioCaptureException(
                $"'{file.FullName}' gives the {AudioChannel.Microphone} channel '{mode.ToWireName()}', "
                + "which is a way of obtaining channel 0, and a microphone is neither.");
        }

        return change;
    }

    private static string Required(FileInfo file, string field, string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new AudioCaptureException(
                $"'{file.FullName}' says nothing under '{field}', so it does not say what changed.")
            : value;

    private static Change Stored(SourceChanged change) => new(
        change.At.ToStorage(),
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
