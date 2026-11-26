using System.Text.Json;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Recording;

public sealed record LastSources(string? MicrophoneId, bool TheWholeMachine, string? ProgramName);

public sealed class SourcesChosenLastTime
{
    private static readonly LastSources Empty = new(null, TheWholeMachine: false, ProgramName: null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public SourcesChosenLastTime(FileInfo location)
    {
        ArgumentNullException.ThrowIfNull(location);
        Location = location;
    }

    public FileInfo Location { get; }

    public static SourcesChosenLastTime OfThisUser() => new(new FileInfo(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MeetingTranscriber",
        "recorder-sources.json")));

    public LastSources? Read()
    {
        try
        {
            if (!File.Exists(Location.FullName))
            {
                return null;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(Location.FullName));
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

    public void KeepTheMicrophone(AudioDevice microphone)
    {
        ArgumentNullException.ThrowIfNull(microphone);
        Write((Read() ?? Empty) with { MicrophoneId = microphone.Id });
    }

    public void KeepTheSource(RecorderSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Write((Read() ?? Empty) with
        {
            TheWholeMachine = source.IsTheWholeMachine,
            ProgramName = source.Follow?.Name,
        });
    }

    private void Write(LastSources kept)
    {
        Location.Directory?.Create();
        File.WriteAllText(
            Location.FullName,
            JsonSerializer.Serialize(new Kept(kept.MicrophoneId, kept.TheWholeMachine, kept.ProgramName), Json));
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed record Kept(string? Microphone, bool WholeMachine, string? Program);
}
