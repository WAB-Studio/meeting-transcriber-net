using System.Text.Json;

using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Recording.Recorder;

public sealed record LastSources(string? MicrophoneId, bool TheWholeMachine, string? ProgramName);

// The recorder's last microphone and source, per user, outside the corpus. A file that will not
// read is no choice at all rather than a failure.
public sealed class SourceChoiceStore(FileInfo location)
{
    private static readonly LastSources Empty = new(null, TheWholeMachine: false, ProgramName: null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SourceChoiceStore OfThisUser() => new(new FileInfo(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MeetingTranscriber",
        "recorder-sources.json")));

    public LastSources? Read()
    {
        try
        {
            if (!File.Exists(location.FullName))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(location.FullName));
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return new LastSources(
                Text(root, "microphone"),
                root.TryGetProperty("wholeMachine", out var whole) && whole.ValueKind == JsonValueKind.True,
                Text(root, "program"));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void KeepMicrophone(AudioDevice microphone) =>
        Write((Read() ?? Empty) with { MicrophoneId = microphone.Id });

    public void KeepSource(RecorderSource source) =>
        Write((Read() ?? Empty) with { TheWholeMachine = source.IsTheWholeMachine, ProgramName = source.Follow?.Name });

    private void Write(LastSources kept)
    {
        location.Directory?.Create();
        File.WriteAllText(
            location.FullName,
            JsonSerializer.Serialize(new Kept(kept.MicrophoneId, kept.TheWholeMachine, kept.ProgramName), Json));
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed record Kept(string? Microphone, bool WholeMachine, string? Program);
}
