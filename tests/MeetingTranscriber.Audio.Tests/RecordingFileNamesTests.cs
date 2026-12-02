using System.Reflection;

using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Tests;

public sealed class RecordingFileNamesTests : IDisposable
{
    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public RecordingFileNamesTests() => folder.Create();

    [Fact]
    public void Every_name_the_engine_declares_is_one_the_corpus_can_place()
    {
        var declared = typeof(BlockSpool).Assembly.GetTypes()
            .Where(type => type.IsPublic)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(field => field is { IsLiteral: true, FieldType: { } kind } && kind == typeof(string))
            .Where(field => field.Name is "FileName" or "Extension")
            .Select(field => (Owner: $"{field.DeclaringType!.Name}.{field.Name}", Name: (string)field.GetRawConstantValue()!))
            .ToArray();

        declared.Length.ShouldBeGreaterThanOrEqualTo(7);

        foreach (var (owner, name) in declared)
        {
            var asWritten = name.StartsWith('.') ? $"loopback{name}" : name;
            RecordingFiles.Classify(asWritten).ShouldNotBe(SpoolFile.Unknown, owner);
        }
    }

    [Fact]
    public void A_folder_a_recording_wrote_holds_only_files_the_corpus_can_name()
    {
        Fabricated.Spool(
            folder,
            AudioChannel.Loopback,
            StereoFloat,
            Fabricated.Packets(AudioChannel.Loopback, StereoFloat, 48_000, 0, 3, Fabricated.Bursts(0.5)));
        Fabricated.Spool(
            folder,
            AudioChannel.Microphone,
            CheapMicrophone,
            Fabricated.Packets(AudioChannel.Microphone, CheapMicrophone, 44_100, 0, 3, Fabricated.Bursts(0.5)));

        SpoolManifest.Write(folder, Card());
        SpoolChanges.Append(folder, Moving());
        RecordingPauses.Append(folder, new PauseLine(PauseMark.Paused, 1_000, Moving().At));
        RecordingPauses.Append(folder, new PauseLine(PauseMark.Resumed, 2_000, Moving().At));

        BlockSpool.ToWav(BlockSpool.FileFor(folder, AudioChannel.Loopback));
        BlockSpool.ToWav(BlockSpool.FileFor(folder, AudioChannel.Microphone));

        MeetingAudio.Materialise(folder);

        using var capture = CaptureMark.Take(folder);
        using var reading = ReadingMark.Take(folder);
        using var saving = SavingMark.Take(folder);

        var written = folder.EnumerateFiles().Select(file => file.Name).ToArray();

        written.ShouldBe(
            [
                "manifest.json",
                "changes.jsonl",
                "pauses.jsonl",
                "loopback.blocks",
                "microphone.blocks",
                "loopback.wav",
                "microphone.wav",
                "audio.wav",
                "capture.mark",
                "reading.mark",
                "saving.mark",
            ],
            ignoreOrder: true);

        foreach (var name in written)
        {
            RecordingFiles.Classify(name).ShouldNotBe(SpoolFile.Unknown, name);
        }
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static SpoolCard Card() => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        UtcTimestamp.From(new DateTimeOffset(2026, 9, 7, 13, 47, 0, TimeSpan.Zero)),
        SourceProfile.Multichannel,
        CaptureMode.WholeMachine,
        [
            new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null),
            new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.00000000}.jabra"),
        ]);

    private static SourceChanged Moving() => new(
        UtcTimestamp.From(new DateTimeOffset(2026, 9, 7, 14, 2, 0, TimeSpan.Zero)),
        AudioChannel.Loopback,
        "everything this machine plays",
        "teams (pid 8124)",
        Mode: CaptureMode.WholeMachine);
}
