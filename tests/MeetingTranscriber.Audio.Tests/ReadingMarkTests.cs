namespace MeetingTranscriber.Audio.Tests;

public sealed class ReadingMarkTests : IDisposable
{
    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public ReadingMarkTests() => root.Create();

    [Fact]
    public void A_folder_nobody_is_reading_is_not_being_read()
    {
        var folder = root.CreateSubdirectory("daily");

        ReadingMark.IsHeldIn(folder).ShouldBeFalse();
        Mark(folder).Exists.ShouldBeFalse();

        var nowhere = new DirectoryInfo(Path.Combine(root.FullName, "nowhere"));

        ReadingMark.IsHeldIn(nowhere).ShouldBeFalse();
        Should.Throw<AudioCaptureException>(() => ReadingMark.Take(nowhere))
            .Message.ShouldContain(nowhere.FullName);
    }

    [Fact]
    public void A_read_that_is_under_way_says_so_and_does_not_refuse_a_second_reader()
    {
        var folder = root.CreateSubdirectory("daily");

        using (ReadingMark.Take(folder))
        {
            ReadingMark.IsHeldIn(folder).ShouldBeTrue();

            using (ReadingMark.Take(folder))
            {
                ReadingMark.IsHeldIn(folder).ShouldBeTrue();
            }

            ReadingMark.IsHeldIn(folder).ShouldBeTrue();
        }

        ReadingMark.IsHeldIn(folder).ShouldBeFalse();
        ReadingMark.Take(folder).Dispose();
    }

    [Fact]
    public void A_mark_a_read_left_behind_holds_the_recording_for_nobody()
    {
        var folder = root.CreateSubdirectory("daily");
        ReadingMark.Take(folder).Dispose();

        var mark = Mark(folder);
        mark.Exists.ShouldBeTrue("a read that ended leaves its mark on disk, and this test is about that file");

        mark.Length.ShouldBe(0);

        ReadingMark.IsHeldIn(folder).ShouldBeFalse();

        ReadingMark.IsHeldIn(folder).ShouldBeFalse();
        mark.Refresh();
        mark.Exists.ShouldBeTrue();
    }

    [Fact]
    public void Asking_whether_a_read_is_under_way_neither_answers_itself_nor_costs_a_read()
    {
        var folder = root.CreateSubdirectory("daily");
        ReadingMark.Take(folder).Dispose();

        using (Mark(folder).Open(FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            ReadingMark.IsHeldIn(folder).ShouldBeFalse();
        }

        using (Mark(folder).Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            ReadingMark.IsHeldIn(folder).ShouldBeFalse();
            ReadingMark.Take(folder).Dispose();
        }
    }

    [Fact]
    public void A_read_a_save_and_a_capture_are_three_marks_and_none_answers_for_another()
    {
        var folder = root.CreateSubdirectory("daily");

        using (ReadingMark.Take(folder))
        {
            ReadingMark.IsHeldIn(folder).ShouldBeTrue();
            SavingMark.IsHeldIn(folder).ShouldBeFalse();
            CaptureMark.IsHeldIn(folder).ShouldBeFalse();

            using (SavingMark.Take(folder))
            {
                using (CaptureMark.Take(folder))
                {
                    ReadingMark.IsHeldIn(folder).ShouldBeTrue();
                    SavingMark.IsHeldIn(folder).ShouldBeTrue();
                    CaptureMark.IsHeldIn(folder).ShouldBeTrue();
                }

                CaptureMark.IsHeldIn(folder).ShouldBeFalse();
                SavingMark.IsHeldIn(folder).ShouldBeTrue();
                ReadingMark.IsHeldIn(folder).ShouldBeTrue();
            }

            SavingMark.IsHeldIn(folder).ShouldBeFalse();
            ReadingMark.IsHeldIn(folder).ShouldBeTrue();
        }

        ReadingMark.IsHeldIn(folder).ShouldBeFalse();

        folder.GetFiles().Select(file => file.Name).ShouldBe(
            [CaptureMark.FileName, ReadingMark.FileName, SavingMark.FileName], ignoreOrder: true);
    }

    [Fact]
    public void A_folder_that_will_not_take_the_mark_is_read_all_the_same()
    {
        var folder = root.CreateSubdirectory("daily");
        Directory.CreateDirectory(Path.Combine(folder.FullName, ReadingMark.FileName));

        using (ReadingMark.Take(folder))
        {
            ReadingMark.IsHeldIn(folder).ShouldBeFalse();
        }

        ReadingMark.Take(folder).Dispose();
        ReadingMark.IsHeldIn(folder).ShouldBeFalse();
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
        new(Path.Combine(folder.FullName, ReadingMark.FileName));
}
