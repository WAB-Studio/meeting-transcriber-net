using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Spool;

namespace MeetingTranscriber.Audio.Tests;

public sealed class CaptureMarkTests : IDisposable
{
    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public CaptureMarkTests() => root.Create();

    [Fact]
    public void A_session_takes_the_mark_before_it_opens_a_device()
    {
        var folder = root.CreateSubdirectory(Guid.NewGuid().ToString());

        using (CaptureMark.Take(folder))
        {
            var refused = Should.Throw<AudioCaptureException>(() => CaptureSession.Start(
                folder,
                Guid.NewGuid(),
                new AudioDevice("{no-such-endpoint}", "A microphone no machine has", IsDefault: false)));

            refused.Message.ShouldContain("already recording into");
            refused.Message.ShouldContain(folder.FullName);
        }

        folder.GetFiles().Select(file => file.Name)
            .ShouldBe([CaptureMark.FileName], ignoreOrder: true);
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
}
