using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Tests;

public sealed class PauseMarksTests : IDisposable
{
    private static readonly UtcTimestamp Noon = UtcTimestamp.Parse("2026-10-05T12:00:00.000Z");

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public PauseMarksTests() => folder.Create();

    [Fact]
    public void Stretches_come_back_in_the_order_they_were_written()
    {
        Write(PauseMark.Paused, 100);
        Write(PauseMark.Resumed, 200);
        Write(PauseMark.Paused, 300);
        Write(PauseMark.Resumed, 450);

        RecordingPauses.Stretches(folder).ShouldBe([(100L, (long?)200), (300L, (long?)450)]);
    }

    [Fact]
    public void A_pause_nobody_resumed_has_no_end()
    {
        Write(PauseMark.Paused, 100);

        RecordingPauses.Stretches(folder).ShouldBe([(100L, (long?)null)]);
    }

    [Fact]
    public void No_file_is_no_stretch() => RecordingPauses.Stretches(folder).ShouldBeEmpty();

    [Fact]
    public void A_resume_with_no_pause_is_ignored()
    {
        Write(PauseMark.Resumed, 50);
        Write(PauseMark.Paused, 100);
        Write(PauseMark.Resumed, 200);

        RecordingPauses.Stretches(folder).ShouldBe([(100L, (long?)200)]);
    }

    [Fact]
    public void A_torn_last_line_is_dropped_and_the_ones_before_it_stand()
    {
        Write(PauseMark.Paused, 100);
        Write(PauseMark.Resumed, 200);
        File.AppendAllText(RecordingPauses.In(folder).FullName, "{\"kind\":\"paused\",\"at\":3");

        RecordingPauses.Stretches(folder).ShouldBe([(100L, (long?)200)]);
    }

    [Fact]
    public void A_whole_line_that_does_not_read_is_refused()
    {
        File.WriteAllText(RecordingPauses.In(folder).FullName, "not json" + Environment.NewLine);

        Should.Throw<AudioCaptureException>(() => RecordingPauses.Stretches(folder));
    }

    [Fact]
    public void An_append_behind_a_torn_tail_begins_a_line_of_its_own()
    {
        Write(PauseMark.Paused, 100);
        File.AppendAllText(RecordingPauses.In(folder).FullName, "{\"kind\":\"res");
        Write(PauseMark.Resumed, 200);

        RecordingPauses.Stretches(folder).ShouldBe([(100L, (long?)200)]);
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Write(PauseMark kind, long at) =>
        RecordingPauses.Append(folder, new PauseLine(kind, at, Noon));
}
