namespace MeetingTranscriber.Audio.Tests;

public sealed class CaptureMarkTests : IDisposable
{
    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public CaptureMarkTests() => root.Create();

    [Fact]
    public void A_folder_no_capture_has_touched_is_not_being_recorded_into()
    {
        var folder = root.CreateSubdirectory("daily");

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();
        Mark(folder).Exists.ShouldBeFalse();

        var nowhere = new DirectoryInfo(Path.Combine(root.FullName, "nowhere"));

        CaptureMark.IsHeldIn(nowhere).ShouldBeFalse();
        Should.Throw<AudioCaptureException>(() => CaptureMark.Take(nowhere))
            .Message.ShouldContain(nowhere.FullName);
    }

    [Fact]
    public void A_capture_that_is_running_holds_the_folder_and_refuses_a_second_one()
    {
        var folder = root.CreateSubdirectory("daily");

        using (CaptureMark.Take(folder))
        {
            CaptureMark.IsHeldIn(folder).ShouldBeTrue();

            var refused = Should.Throw<AudioCaptureException>(() => CaptureMark.Take(folder));
            refused.Message.ShouldContain("already recording into");
            refused.Message.ShouldContain(folder.FullName);
        }

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();
        CaptureMark.Take(folder).Dispose();
    }

    [Fact]
    public void A_capture_and_a_save_are_two_marks_and_neither_answers_for_the_other()
    {
        var folder = root.CreateSubdirectory("daily");

        using (CaptureMark.Take(folder))
        {
            SavingMark.IsHeldIn(folder).ShouldBeFalse();

            using (SavingMark.Take(folder))
            {
                CaptureMark.IsHeldIn(folder).ShouldBeTrue();
                SavingMark.IsHeldIn(folder).ShouldBeTrue();
            }

            CaptureMark.IsHeldIn(folder).ShouldBeTrue();
        }

        SavingMark.IsHeldIn(folder).ShouldBeFalse();
        CaptureMark.IsHeldIn(folder).ShouldBeFalse();

        folder.GetFiles().Select(file => file.Name)
            .ShouldBe([CaptureMark.FileName, SavingMark.FileName], ignoreOrder: true);
    }

    [Fact]
    public void A_mark_a_capture_left_behind_holds_the_folder_for_nobody()
    {
        var folder = root.CreateSubdirectory("daily");
        CaptureMark.Take(folder).Dispose();

        var mark = Mark(folder);
        mark.Exists.ShouldBeTrue("a capture that ended leaves its mark on disk, and this test is about that file");

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();
        mark.Refresh();
        mark.Exists.ShouldBeTrue();
    }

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

    [Fact]
    public void A_session_refused_the_claim_it_was_handed_lets_the_folder_go()
    {
        var folder = root.CreateSubdirectory(Guid.NewGuid().ToString());

        Should.Throw<ArgumentNullException>(() => CaptureSession.StartUnder(
            CaptureMark.Take(folder), Guid.NewGuid(), microphone: null!));

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();
    }

    [Fact]
    public void A_session_handed_a_claim_over_somebody_elses_recording_is_refused()
    {
        var folder = root.CreateSubdirectory(Guid.NewGuid().ToString());

        System.IO.File.WriteAllBytes(Path.Combine(folder.FullName, "loopback.blocks"), [1, 2, 3]);

        Should.Throw<AudioCaptureException>(() => CaptureSession.StartUnder(
                CaptureMark.Take(folder),
                Guid.NewGuid(),
                new AudioDevice("{no-such-endpoint}", "A microphone no machine has", IsDefault: false)))
            .Message.ShouldContain("loopback.blocks");

        CaptureMark.IsHeldIn(folder).ShouldBeFalse();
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

    private static FileInfo Mark(DirectoryInfo folder) =>
        new(Path.Combine(folder.FullName, CaptureMark.FileName));
}
