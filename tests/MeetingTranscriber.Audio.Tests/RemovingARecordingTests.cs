using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Tests;

public sealed class RemovingARecordingTests : IDisposable
{
    private static readonly StreamFormat Format = new(48_000, 2, 32, SampleEncoding.IeeeFloat);

    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public RemovingARecordingTests() => root.Create();

    [Fact]
    public void A_recording_the_corpus_holds_is_removed_without_being_asked_whether_it_is_decided()
    {
        Recorded("daily");
        var actual = UnfinishedRecordings.At(Folder("daily"));
        var claimsStillRecording = actual with { Running = true };

        Should.Throw<AudioCaptureException>(claimsStillRecording.EnsureThereIsSomethingToDecide);

        UnfinishedRecordings.RemoveNowTheCorpusHoldsIt(claimsStillRecording);

        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_something_is_holding_is_not_removed()
    {
        Recorded("daily");
        var recording = UnfinishedRecordings.At(Folder("daily"));

        using (SavingMark.Take(Folder("daily")))
        {
            var refused = Should.Throw<AudioCaptureException>(
                () => UnfinishedRecordings.RemoveNowTheCorpusHoldsIt(recording));
            refused.Message.ShouldContain("A save of the recording");
        }

        Folder("daily").Exists.ShouldBeTrue();

        using (ReadingMark.Take(Folder("daily")))
        {
            var refused = Should.Throw<AudioCaptureException>(
                () => UnfinishedRecordings.RemoveNowTheCorpusHoldsIt(recording));
            refused.Message.ShouldContain("is reading the recording");
        }

        Folder("daily").Exists.ShouldBeTrue();
    }

    public void Dispose()
    {
        try
        {
            root.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private DirectoryInfo Folder(string name) => new(Path.Combine(root.FullName, name));

    private void Recorded(string name)
    {
        var folder = Folder(name);
        folder.Create();
        var meeting = Guid.NewGuid();

        foreach (var channel in new[] { AudioChannel.Loopback, AudioChannel.Microphone })
        {
            using var writer = SpoolWriter.Create(BlockSpool.FileFor(folder, channel), channel, Format);
            foreach (var packet in Fabricated.Packets(
                channel, Format, Format.SampleRate, 0, 0.5, Fabricated.Bursts(0.25)))
            {
                writer.Write(packet);
            }
        }

        SpoolManifest.Write(folder, new SpoolCard(
            meeting,
            Guid.NewGuid(),
            UtcTimestamp.Parse("2026-08-15T09:41:07.250Z"),
            SourceProfile.Multichannel,
            CaptureMode.WholeMachine,
            [
                new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null),
                new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.0}.jabra"),
            ]));
    }
}
