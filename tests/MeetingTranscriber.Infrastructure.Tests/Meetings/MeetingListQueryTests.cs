using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class MeetingListQueryTests
{
    private const int InTheCorpus = 4;

    private const int OnTheList = 2;

    private static readonly UtcTimestamp Recorded =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    private static readonly TimeProvider Clock =
        new FakeClock(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void The_list_narrows_in_the_database()
    {
        using var corpus = new TemporaryCorpus();

        using var heard = EmittedSql.Over(corpus.Root);
        using var context = corpus.OpenMigrated();

        Add(context, NewMeeting());
        Add(context, OnItsWayOut(NewMeeting()));
        Add(context, OnItsWayOut(NewMeeting()));

        var unsettled = OnItsWayOut(NewMeeting());
        Add(context, unsettled);
        Add(context, AwaitingUser(unsettled.Id));

        heard.Forget();
        var listed = new MeetingWork(context, Clock).Listed();
        var narrowed = heard.Reading("meetings");

        listed.Count.ShouldBe(OnTheList);

        narrowed.Sql.ShouldContain("\"lifecycle_state\" = 'active'");
        narrowed.Sql.ShouldContain("\"state\" = 'awaiting_user'");

        narrowed.Reads.ShouldBeInRange(1, InTheCorpus - 1);
    }

    private static void Add<TRow>(CorpusDbContext context, TRow row)
        where TRow : class
    {
        context.Add(row);
        context.SaveChanges();
    }

    private static Meeting NewMeeting() => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = Recorded,
        SourceProfile = SourceProfile.Multichannel,
        Language = "es",
        CreatedAt = Recorded,
        UpdatedAt = Recorded,
    };

    private static Meeting OnItsWayOut(Meeting meeting)
    {
        meeting.LifecycleState = LifecycleState.Deleting;
        meeting.DeletedAt = Recorded;
        return meeting;
    }

    private static ProcessingJob AwaitingUser(Guid meeting)
    {
        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/1", Recorded);

        job.Start(Recorded);
        job.RecoverAfterRestart().ShouldBeTrue();

        return job;
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
