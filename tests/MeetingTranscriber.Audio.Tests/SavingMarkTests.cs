using System.ComponentModel;

using MeetingTranscriber.Audio.Spool;

namespace MeetingTranscriber.Audio.Tests;

public sealed class SavingMarkTests : IDisposable
{
    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public SavingMarkTests() => root.Create();

    [Fact]
    public void A_folder_no_save_has_touched_is_not_being_saved()
    {
        var folder = root.CreateSubdirectory("daily");

        SavingMark.IsHeldIn(folder).ShouldBeFalse();
        Mark(folder).Exists.ShouldBeFalse();

        var nowhere = new DirectoryInfo(Path.Combine(root.FullName, "nowhere"));

        SavingMark.IsHeldIn(nowhere).ShouldBeFalse();
        Should.Throw<AudioCaptureException>(() => SavingMark.Take(nowhere))
            .Message.ShouldContain(nowhere.FullName);
    }

    [Fact]
    public void A_save_that_is_running_holds_the_folder_and_refuses_a_second_one()
    {
        var folder = root.CreateSubdirectory("daily");

        using (SavingMark.Take(folder))
        {
            SavingMark.IsHeldIn(folder).ShouldBeTrue();

            var refused = Should.Throw<AudioCaptureException>(() => SavingMark.Take(folder));
            refused.Message.ShouldContain("already running");
            refused.Message.ShouldContain(folder.FullName);
        }

        SavingMark.IsHeldIn(folder).ShouldBeFalse();
        SavingMark.Take(folder).Dispose();
    }

    [Fact]
    public void Asking_whether_a_save_is_running_neither_answers_itself_nor_costs_a_save()
    {
        var folder = root.CreateSubdirectory("daily");
        SavingMark.Take(folder).Dispose();

        using (Mark(folder).Open(FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            SavingMark.IsHeldIn(folder).ShouldBeFalse();
        }

        using (Mark(folder).Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            SavingMark.IsHeldIn(folder).ShouldBeFalse();
            SavingMark.Take(folder).Dispose();
        }

        using var asked = new ManualResetEventSlim(initialState: false);
        var asking = new Thread(() =>
        {
            using var question = Mark(folder).Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            asked.Set();
            Thread.Sleep(250);
        });

        asking.Start();
        asked.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)
            .ShouldBeTrue("the question was never asked.");

        SavingMark.Take(folder).Dispose();
        asking.Join();
    }

    [Fact]
    public void A_mark_a_save_left_behind_holds_the_recording_for_nobody()
    {
        var folder = root.CreateSubdirectory("daily");
        SavingMark.Take(folder).Dispose();

        var mark = Mark(folder);
        mark.Exists.ShouldBeTrue("a save that ended leaves its mark on disk, and this test is about that file");

        SavingMark.IsHeldIn(folder).ShouldBeFalse();

        SavingMark.IsHeldIn(folder).ShouldBeFalse();
        mark.Refresh();
        mark.Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_save_the_process_died_in_the_middle_of_leaves_the_recording_decidable_again()
    {
        var folder = root.CreateSubdirectory("daily");
        SavingMark.Take(folder).Dispose();
        var mark = Mark(folder);

        using var holder = AnotherProcess.Holding(mark, FileShare.Read);
        try
        {
            AnotherProcess.HasTakenIt(holder);
            SavingMark.IsHeldIn(folder).ShouldBeTrue();

            Should.Throw<AudioCaptureException>(() => SavingMark.Take(folder));
        }
        finally
        {
            try
            {
                if (!holder.HasExited)
                {
                    holder.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ending) when (
                ending is InvalidOperationException or Win32Exception or AggregateException)
            {
            }

            holder.WaitForExit();
        }

        mark.Refresh();
        mark.Exists.ShouldBeTrue();

        SavingMark.IsHeldIn(folder).ShouldBeFalse(
            "the mark still reads as held after the only process holding it is gone. Either the "
            + "mark means its existence rather than a handle, which is what this test is here to "
            + "refuse, or something else on this machine had the file open for the one instant "
            + "this was asked — IsHeldIn answers 'held' to any IOException, deliberately.");

        SavingMark.Take(folder).Dispose();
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
        new(Path.Combine(folder.FullName, SavingMark.FileName));
}
