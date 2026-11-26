using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class MeetingWorkTests
{
    private static readonly UtcTimestamp Recorded =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    private static readonly UtcTimestamp Later =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 10, 0, 0, TimeSpan.Zero));

    private static readonly Guid Tied = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly Guid AlsoTied = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly Guid Newest = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static readonly TimeProvider Clock =
        new FakeClock(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_recorded_meeting_says_what_it_is_owed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        var listed = new MeetingWork(context, Clock).Listed();

        listed.Count.ShouldBe(1);
        listed[0].Meeting.Id.ShouldBe(meeting);
        listed[0].Owed.Stage.ShouldBe(MeetingStage.Recorded);
        listed[0].Owed.Next.ShouldBe(JobKind.Transcribe);
    }

    [Fact]
    public void A_meeting_being_recorded_is_listed_and_offered_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Add(context, NewMeeting(Guid.NewGuid()));

        var listed = new MeetingWork(context, Clock).Listed();

        listed.Count.ShouldBe(1);
        listed[0].Owed.Stage.ShouldBe(MeetingStage.Recording);
        listed[0].Owed.CanStart.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Meetings_are_listed_newest_first_and_ties_by_id_however_they_were_written(
        bool newestWrittenFirst)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        if (newestWrittenFirst)
        {
            Add(context, NewMeeting(Newest, Later));
            Add(context, NewMeeting(AlsoTied, Recorded));
            Add(context, NewMeeting(Tied, Recorded));
        }
        else
        {
            Add(context, NewMeeting(Tied, Recorded));
            Add(context, NewMeeting(AlsoTied, Recorded));
            Add(context, NewMeeting(Newest, Later));
        }

        new MeetingWork(context, Clock).Listed()
            .Select(listed => listed.Meeting.Id)
            .ShouldBe([Newest, Tied, AlsoTied]);
    }

    [Fact]
    public void A_meeting_on_its_way_out_is_owed_nothing_and_is_not_listed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        var row = context.Meetings.Single(stored => stored.Id == meeting);
        row.LifecycleState = LifecycleState.Deleting;
        row.DeletedAt = Recorded;
        context.SaveChanges();

        new MeetingWork(context, Clock).Listed().ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_on_its_way_out_stopped_on_a_person_is_listed_and_offers_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var uncertain = work.Take(meeting);
        uncertain.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        uncertain.RecoverAfterRestart().ShouldBeTrue();

        var row = context.Meetings.Single(stored => stored.Id == meeting);
        row.LifecycleState = LifecycleState.Deleting;
        row.DeletedAt = Recorded;
        context.SaveChanges();

        var listed = work.Listed();

        listed.Count.ShouldBe(1);
        listed[0].Meeting.Id.ShouldBe(meeting);
        listed[0].Owed.IsAwaitingUser.ShouldBeTrue();

        listed[0].Owed.CanStart.ShouldBeFalse();
        listed[0].Owed.CanDecline.ShouldBeFalse();
    }

    [Fact]
    public void A_meeting_on_its_way_out_is_listed_for_a_charge_its_own_stage_says_nothing_about()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        var interrupted = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Capture, $"{meeting}/capture-1", Recorded);
        interrupted.Start(Recorded);
        interrupted.RecoverAfterRestart().ShouldBeTrue();
        Add(context, interrupted);

        var row = context.Meetings.Single(stored => stored.Id == meeting);
        row.LifecycleState = LifecycleState.Deleting;
        row.DeletedAt = Recorded;
        context.SaveChanges();

        var listed = new MeetingWork(context, Clock).Listed();

        listed.Count.ShouldBe(1);
        listed[0].Meeting.Id.ShouldBe(meeting);
        listed[0].Owed.IsAwaitingUser.ShouldBeTrue();
        listed[0].Owed.CanStart.ShouldBeFalse();
    }

    [Fact]
    public void Taking_a_stage_queues_its_work_and_starts_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        var job = new MeetingWork(context, Clock).Take(meeting);

        job.Kind.ShouldBe(JobKind.Transcribe);
        job.State.ShouldBe(JobState.Pending);
        job.Attempt.ShouldBe(0);
        job.StartedAt.ShouldBeNull();
    }

    [Fact]
    public void A_work_built_on_an_instant_writes_every_row_at_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var stopped = UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 45, 0, TimeSpan.Zero));

        var job = new MeetingWork(context, stopped).Take(meeting);

        job.CreatedAt.ShouldBe(stopped);

        job.CreatedAt.ShouldNotBe(UtcTimestamp.From(TimeProvider.System.GetUtcNow()));
    }

    [Fact]
    public void A_stage_taken_only_if_it_is_offered_is_queued_once_and_refuses_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var stopped = UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 45, 0, TimeSpan.Zero));
        var work = new MeetingWork(context, stopped);

        var queued = work.TakeIfItIsOffered(meeting, JobKind.Transcribe);

        queued.ShouldNotBeNull();
        queued.Kind.ShouldBe(JobKind.Transcribe);
        queued.CreatedAt.ShouldBe(stopped);

        work.TakeIfItIsOffered(meeting, JobKind.Transcribe).ShouldBeNull();
        context.ProcessingJobs.Count(job => job.MeetingId == meeting).ShouldBe(1);
    }

    [Fact]
    public void Queueing_inside_a_transaction_the_caller_opened_joins_it_rather_than_refusing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        using (var write = context.Database.BeginTransaction())
        {
            work.TakeIfItIsOffered(meeting, JobKind.Transcribe).ShouldNotBeNull();
            write.Rollback();
        }

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void A_stage_the_meeting_is_not_offering_is_not_queued_in_its_place()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        new MeetingWork(context, Clock).TakeIfItIsOffered(meeting, JobKind.Extract).ShouldBeNull();

        context.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void A_stage_already_taken_is_not_offered_a_second_time()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        work.Take(meeting);

        work.On(meeting).Standing.ShouldBe(StageStanding.Underway);
        work.On(meeting).CanStart.ShouldBeFalse();
        Should.Throw<MeetingStageException>(() => work.Take(meeting));
    }

    [Fact]
    public void A_stage_whose_work_has_been_sent_can_be_neither_taken_nor_left()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var job = work.Take(meeting);
        job.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        context.SaveChanges();

        work.On(meeting).Standing.ShouldBe(StageStanding.Running);
        work.On(meeting).CanStart.ShouldBeFalse();
        work.On(meeting).CanDecline.ShouldBeFalse();
        Should.Throw<MeetingStageException>(() => work.Take(meeting));
        Should.Throw<MeetingStageException>(() => work.Decline(meeting));

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.MeetingId == meeting).State.ShouldBe(JobState.Running);
    }

    [Fact]
    public void A_stage_asked_for_and_not_yet_run_can_be_taken_back()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var queued = work.Take(meeting);
        var left = work.Decline(meeting);

        left.Id.ShouldBe(queued.Id);
        left.State.ShouldBe(JobState.Cancelled);

        context.ProcessingJobs.Count(job => job.MeetingId == meeting).ShouldBe(1);

        var owed = work.On(meeting);
        owed.Standing.ShouldBe(StageStanding.Declined);
        owed.CanStart.ShouldBeTrue();
    }

    [Fact]
    public void Declining_a_stage_leaves_the_meeting_where_it_was_with_the_same_action()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var declined = work.Decline(meeting);

        declined.State.ShouldBe(JobState.Cancelled);

        var owed = work.On(meeting);
        owed.Stage.ShouldBe(MeetingStage.Recorded);
        owed.Next.ShouldBe(JobKind.Transcribe);
        owed.Standing.ShouldBe(StageStanding.Declined);
        owed.CanStart.ShouldBeTrue();
    }

    [Fact]
    public void A_stage_declined_can_be_taken_later()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        work.Decline(meeting);
        var taken = work.Take(meeting);

        taken.State.ShouldBe(JobState.Pending);
        context.ProcessingJobs.Count(job => job.MeetingId == meeting && job.Kind == JobKind.Transcribe)
            .ShouldBe(2);
        work.On(meeting).Standing.ShouldBe(StageStanding.Underway);
    }

    [Fact]
    public void Declining_twice_says_nothing_new_and_writes_nothing_new()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var first = work.Decline(meeting);
        var again = work.Decline(meeting);

        again.Id.ShouldBe(first.Id);
        context.ProcessingJobs.Count(job => job.MeetingId == meeting).ShouldBe(1);
    }

    [Fact]
    public void What_a_meeting_is_waiting_for_is_the_same_after_the_application_is_reopened()
    {
        using var corpus = new TemporaryCorpus();
        Guid untouched;
        Guid declined;
        Guid taken;

        using (var writing = corpus.OpenMigrated())
        {
            var work = new MeetingWork(writing, Clock);
            untouched = Record(writing);
            declined = Record(writing);
            taken = Record(writing);

            work.Decline(declined);
            work.Take(taken);
        }

        using var reading = corpus.Open();
        var reopened = new MeetingWork(reading, Clock);

        reopened.On(untouched).Standing.ShouldBe(StageStanding.Offered);

        reopened.On(declined).Standing.ShouldBe(StageStanding.Declined);
        reopened.On(declined).Stage.ShouldBe(MeetingStage.Recorded);
        reopened.On(declined).Next.ShouldBe(JobKind.Transcribe);

        reopened.On(taken).Standing.ShouldBe(StageStanding.Underway);
        reopened.On(taken).CanStart.ShouldBeFalse();
    }

    [Fact]
    public void A_transcribed_meeting_reopens_owed_a_summary()
    {
        using var corpus = new TemporaryCorpus();
        Guid meeting;

        using (var writing = corpus.OpenMigrated())
        {
            meeting = Record(writing);
            Add(writing, NewArtifact(meeting, ArtifactKind.DeepgramResponse));
        }

        using var reading = corpus.Open();
        var owed = new MeetingWork(reading, Clock).On(meeting);

        owed.Stage.ShouldBe(MeetingStage.Transcribed);
        owed.Next.ShouldBe(JobKind.Extract);
    }

    [Fact]
    public void A_meeting_this_corpus_does_not_hold_is_said_so_rather_than_answered_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).On(Guid.NewGuid()));
    }

    [Fact]
    public void A_meeting_with_an_unsettled_charge_offers_nothing_and_says_why()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var uncertain = work.Take(meeting);
        uncertain.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        uncertain.RecoverAfterRestart().ShouldBeTrue();
        context.SaveChanges();

        var owed = work.On(meeting);
        owed.Standing.ShouldBe(StageStanding.AwaitingUser);
        owed.IsAwaitingUser.ShouldBeTrue();
        owed.CanStart.ShouldBeFalse();
        owed.CanDecline.ShouldBeFalse();

        Should.Throw<MeetingStageException>(() => work.Take(meeting));
        Should.Throw<MeetingStageException>(() => work.Decline(meeting));
    }

    [Fact]
    public void A_meeting_stopped_on_a_person_is_queued_again_when_somebody_tries_it_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var uncertain = work.Take(meeting);
        uncertain.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        uncertain.RecoverAfterRestart().ShouldBeTrue();
        context.SaveChanges();

        var tried = work.TryAgain(meeting);

        tried.Count.ShouldBe(1);
        tried[0].Id.ShouldBe(uncertain.Id);
        tried[0].State.ShouldBe(JobState.Pending);
        tried[0].AwaitingReason.ShouldBeNull();
        tried[0].NextAttemptAt.ShouldBeNull();

        tried[0].Attempt.ShouldBe(1);

        work.On(meeting).Standing.ShouldBe(StageStanding.Underway);
    }

    [Fact]
    public void Trying_again_requeues_every_job_waiting_on_a_person_not_only_the_stage_it_offers()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        var transcription = work.Take(meeting);
        transcription.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        transcription.RecoverAfterRestart().ShouldBeTrue();
        context.SaveChanges();

        var capture = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Capture, $"{meeting}/capture-1", Recorded);
        capture.Start(Recorded);
        capture.RecoverAfterRestart().ShouldBeTrue();
        Add(context, capture);

        var tried = work.TryAgain(meeting);

        tried.Select(job => job.Id).ShouldBe([transcription.Id, capture.Id], ignoreOrder: true);
        tried.ShouldAllBe(job => job.State == JobState.Pending);
    }

    [Fact]
    public void Trying_again_a_meeting_nobody_is_waiting_on_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TryAgain(meeting));

        context.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void Trying_again_a_meeting_this_corpus_does_not_hold_is_said_so_rather_than_answered_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).TryAgain(Guid.NewGuid()));
    }

    [Fact]
    public void A_summary_under_way_is_stopped_and_offered_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);
        var work = new MeetingWork(context, Clock);

        var job = work.Take(meeting);
        job.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        context.SaveChanges();

        var stopped = work.StopTheSummary(meeting);

        stopped.Id.ShouldBe(job.Id);
        stopped.State.ShouldBe(JobState.Cancelled);

        var owed = work.On(meeting);
        owed.Standing.ShouldBe(StageStanding.Declined);
        owed.CanStart.ShouldBeTrue();
        owed.Next.ShouldBe(JobKind.Extract);
    }

    [Fact]
    public void Stopping_refuses_a_meeting_whose_summary_is_not_running()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.StopTheSummary(meeting));

        work.Take(meeting);
        Should.Throw<MeetingStageException>(() => work.StopTheSummary(meeting));
    }

    [Fact]
    public void Stopping_a_meeting_this_corpus_does_not_hold_is_said_so_rather_than_answered_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).StopTheSummary(Guid.NewGuid()))
            .Message.ShouldContain("holds no meeting");
    }

    [Fact]
    public void Summarising_again_queues_a_new_summary_and_leaves_the_one_before()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var work = new MeetingWork(context, Clock);
        var before = context.ProcessingJobs.Single(row => row.MeetingId == meeting && row.Kind == JobKind.Extract);
        var summaryBefore = context.Artifacts.Single(row => row.MeetingId == meeting && row.Kind == ArtifactKind.Extraction);

        var job = work.SummariseAgain(meeting);

        job.Kind.ShouldBe(JobKind.Extract);
        job.State.ShouldBe(JobState.Pending);
        job.IdempotencyKey.ShouldBe($"{meeting}/2");
        job.IdempotencyKey.ShouldNotBe(before.IdempotencyKey);
        before.State.ShouldBe(JobState.Succeeded);
        context.Artifacts.Single(row => row.Id == summaryBefore.Id).Sha256.ShouldBe(summaryBefore.Sha256);
        work.On(meeting).Standing.ShouldBe(StageStanding.Underway);
    }

    [Fact]
    public void A_meeting_not_yet_summarised_is_not_summarised_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).SummariseAgain(meeting));

        context.ProcessingJobs.Count(row => row.Kind == JobKind.Extract).ShouldBe(0);
    }

    [Fact]
    public void A_summary_asked_for_again_is_not_asked_for_twice()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var work = new MeetingWork(context, Clock);

        work.SummariseAgain(meeting);

        Should.Throw<MeetingStageException>(() => work.SummariseAgain(meeting));
        context.ProcessingJobs.Count(row => row.MeetingId == meeting && row.Kind == JobKind.Extract).ShouldBe(2);
    }

    [Fact]
    public void A_meeting_stopped_on_a_person_is_not_summarised_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var stuck = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/2", Later);
        stuck.Start(Later);
        stuck.AwaitUser("a restart found it running");
        Add(context, stuck);

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).SummariseAgain(meeting));
        context.ProcessingJobs.Count(row => row.MeetingId == meeting && row.Kind == JobKind.Extract).ShouldBe(2);
    }

    [Fact]
    public void A_meeting_on_its_way_out_is_not_summarised_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var row = context.Meetings.Single(candidate => candidate.Id == meeting);
        row.LifecycleState = LifecycleState.Deleting;
        row.DeletedAt = Recorded;
        context.SaveChanges();

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).SummariseAgain(meeting));
        context.ProcessingJobs.Count(job => job.MeetingId == meeting && job.Kind == JobKind.Extract).ShouldBe(1);
    }

    [Fact]
    public void A_meeting_the_corpus_does_not_hold_is_not_summarised_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<MeetingStageException>(() => new MeetingWork(context, Clock).SummariseAgain(Guid.NewGuid()))
            .Message.ShouldContain("holds no meeting");
    }

    [Fact]
    public void A_second_summary_that_is_running_is_stopped_like_the_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var work = new MeetingWork(context, Clock);

        var job = work.SummariseAgain(meeting);
        job.Start(UtcTimestamp.From(Clock.GetUtcNow()));
        context.SaveChanges();
        work.On(meeting).CanStop.ShouldBeTrue();

        work.StopTheSummary(meeting).State.ShouldBe(JobState.Cancelled);
        work.On(meeting).CanRerun.ShouldBeTrue();
    }

    [Fact]
    public void A_second_summary_waiting_to_run_is_stopped_before_it_runs()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Summarised(context);
        var work = new MeetingWork(context, Clock);

        var job = work.SummariseAgain(meeting);
        work.On(meeting).CanStop.ShouldBeTrue();

        work.StopTheSummary(meeting).Id.ShouldBe(job.Id);

        context.ProcessingJobs.Single(row => row.Id == job.Id).State.ShouldBe(JobState.Cancelled);
        work.On(meeting).CanRerun.ShouldBeTrue();
    }

    [Fact]
    public void One_meetings_answer_is_never_read_off_anothers()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var mine = Record(context);
        var theirs = Record(context);
        var work = new MeetingWork(context, Clock);

        work.Decline(theirs);

        work.On(mine).Standing.ShouldBe(StageStanding.Offered);
        work.On(theirs).Standing.ShouldBe(StageStanding.Declined);
    }

    [Fact]
    public void Transcribing_again_queues_a_transcription_of_a_meeting_that_already_has_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);
        var work = new MeetingWork(context, Clock);

        var job = work.TranscribeAgain(meeting);

        job.MeetingId.ShouldBe(meeting);
        job.Kind.ShouldBe(JobKind.Transcribe);
        job.State.ShouldBe(JobState.Pending);
        job.IdempotencyKey.ShouldBe($"{meeting}/2");

        context.ProcessingJobs.Count(row => row.MeetingId == meeting && row.Kind == JobKind.Transcribe)
            .ShouldBe(2);
    }

    [Fact]
    public void Transcribing_again_a_meeting_never_transcribed_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting));

        context.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void Transcribing_again_a_meeting_on_its_way_out_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);
        var row = context.Meetings.Single(candidate => candidate.Id == meeting);
        row.LifecycleState = LifecycleState.Deleting;
        row.DeletedAt = Recorded;
        context.SaveChanges();
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting));

        context.ProcessingJobs.Count(row => row.MeetingId == meeting).ShouldBe(1);
    }

    [Fact]
    public void Transcribing_again_a_meeting_stopped_on_a_person_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Transcribed(context);

        var capture = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Capture, $"{meeting}/capture-1", Recorded);
        capture.Start(Recorded);
        capture.RecoverAfterRestart().ShouldBeTrue();
        Add(context, capture);

        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting));

        context.ProcessingJobs.Count(row => row.MeetingId == meeting && row.Kind == JobKind.Transcribe)
            .ShouldBe(1);
    }

    [Fact]
    public void Transcribing_again_a_meeting_with_a_transcription_already_queued_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Guid.NewGuid();
        Add(context, NewMeeting(meeting));
        MeetingRows.Transcribed(context, meeting, Recorded, responseSha256: new string('a', 64));
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting));

        context.ProcessingJobs.Count(row => row.MeetingId == meeting && row.Kind == JobKind.Transcribe)
            .ShouldBe(1);
    }

    [Fact]
    public void Transcribing_again_a_meeting_whose_response_name_is_outside_the_series_is_refused_and_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);
        Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, "somebody-elses.json"),
            ByteSize = 4,
            Sha256 = new string('a', 64),
            ConfirmedAt = Recorded,
        });
        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting));

        context.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void An_unsound_response_name_is_refused_ahead_of_a_meeting_stopped_on_a_person()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Record(context);

        Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, "somebody-elses.json"),
            ByteSize = 4,
            Sha256 = new string('a', 64),
            ConfirmedAt = Recorded,
        });

        var capture = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Capture, $"{meeting}/capture-1", Recorded);
        capture.Start(Recorded);
        capture.RecoverAfterRestart().ShouldBeTrue();
        Add(context, capture);

        var work = new MeetingWork(context, Clock);

        Should.Throw<MeetingStageException>(() => work.TranscribeAgain(meeting))
            .Message.ShouldContain("not a name in the series");
    }

    private static Guid Transcribed(CorpusDbContext context)
    {
        var meeting = Record(context);

        Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, ResponseVersions.First),
            ByteSize = 1024,
            Sha256 = new string('a', 64),
            ConfirmedAt = Recorded,
        });

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/1", Recorded);
        job.Start(Recorded);
        job.Succeed(Recorded);
        Add(context, job);

        return meeting;
    }

    private static Guid Summarised(CorpusDbContext context)
    {
        var meeting = Transcribed(context);

        Add(context, NewArtifact(meeting, ArtifactKind.Extraction));

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/1", Recorded);
        job.Start(Recorded);
        job.Succeed(Recorded);
        Add(context, job);

        return meeting;
    }

    private static Guid Record(CorpusDbContext context)
    {
        var meeting = Guid.NewGuid();
        Add(context, NewMeeting(meeting));
        Add(context, NewArtifact(meeting, ArtifactKind.Audio));
        return meeting;
    }

    private static void Add(CorpusDbContext context, object row)
    {
        context.Add(row);
        context.SaveChanges();
    }

    private static Meeting NewMeeting(Guid id) => NewMeeting(id, Recorded);

    private static Meeting NewMeeting(Guid id, UtcTimestamp startedAt) => new()
    {
        Id = id,
        StartedAt = startedAt,
        SourceProfile = SourceProfile.Multichannel,
        Language = "es",
        CreatedAt = Recorded,
        UpdatedAt = Recorded,
    };

    private static Artifact NewArtifact(Guid meeting, ArtifactKind kind) => new()
    {
        Id = Guid.NewGuid(),
        MeetingId = meeting,
        Kind = kind,
        Origin = kind.OriginOf(),
        RelativePath = $"meetings/{meeting}/{kind}",
        ByteSize = 1024,
        Sha256 = new string('a', 64),
        ConfirmedAt = Recorded,
    };

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
