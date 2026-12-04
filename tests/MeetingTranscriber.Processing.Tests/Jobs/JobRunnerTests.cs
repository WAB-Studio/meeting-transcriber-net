using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Jobs;
using MeetingTranscriber.Processing.Summaries;
using MeetingTranscriber.Processing.Tests.Summaries;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Tests.Jobs;

public sealed class JobRunnerTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    [Fact]
    public async Task A_queued_transcription_comes_back_transcribed_with_nothing_pressed()
    {
        using var corpus = new TemporaryCorpus();
        Guid meeting, jobId;

        using (var context = corpus.OpenMigrated())
        {
            meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken);

        run.Ran.ShouldBe([jobId]);
        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Succeeded);
        reopened.Artifacts.Count(row => row.MeetingId == meeting).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Nothing_waiting_on_a_person_is_ever_started_by_itself()
    {
        using var corpus = new TemporaryCorpus();

        using (var context = corpus.OpenMigrated())
        {
            var waiting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var waitingJob = new MeetingJobs(context, When).Take(waiting);
            waitingJob.Start(When);
            waitingJob.AwaitUser("a restart found this job running");
            context.SaveChanges();

            var retrying = RecordedMeetings.Recorded(
                context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
            var retryingJob = new MeetingJobs(context, When).Take(retrying);
            retryingJob.Start(When);

            var notBefore = UtcTimestamp.From(TimeProvider.System.GetUtcNow()) + Duration.FromMilliseconds(3_600_000);
            retryingJob.FailRetryable("a transient failure", notBefore);
            context.SaveChanges();
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Ran.ShouldBeEmpty();
        called.ShouldBeFalse();
    }

    [Fact]
    public async Task A_job_of_a_kind_nothing_runs_is_left_where_it_is()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = ProcessingJob.Queue(
                Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/extract", When);
            context.ProcessingJobs.Add(job);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Ran.ShouldBeEmpty();
        called.ShouldBeFalse();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Pending);
    }

    [Fact]
    public async Task A_call_the_provider_refused_leaves_the_stage_offered_again()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        TranscriptionSender send = (_, _, _, _) => throw new DeepgramCallException(
            "Deepgram would not accept this machine's key.", JobFailure.KeyRefused);

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Left.Count.ShouldBe(1);

        using var reopened = corpus.Open();
        var job2 = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job2.State.ShouldBe(JobState.FailedPermanent);
        job2.LastError.ShouldNotBeNull();
        job2.Failure.ShouldBe(JobFailure.KeyRefused);
    }

    [Fact]
    public async Task A_call_that_may_already_have_been_charged_for_stops_on_a_person()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        TranscriptionSender send = (_, _, _, _) => throw new DeepgramCallException(
            "Deepgram failed the request on its own side.", whyNothingWasCharged: null);

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Left.Count.ShouldBe(1);

        using var reopened = corpus.Open();
        var job2 = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job2.State.ShouldBe(JobState.AwaitingUser);
        job2.AwaitingReason.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_send_the_application_walked_out_of_leaves_the_job_where_a_restart_will_find_it()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        using var walkingOut = new CancellationTokenSource();
        TranscriptionSender send = (_, _, _, stopping) =>
        {
            walkingOut.Cancel();
            stopping.ThrowIfCancellationRequested();
            return Task.FromResult(0L);
        };

        await Should.ThrowAsync<OperationCanceledException>(() => JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, walkingOut.Token));

        using var reopened = corpus.Open();
        var job2 = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job2.State.ShouldBe(JobState.Running);
        job2.Attempt.ShouldBe(1);
    }

    [Fact]
    public async Task A_meeting_transcribed_while_its_job_waited_is_not_sent_and_its_job_succeeds()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

            MeetingRows.Transcribed(context, meeting, When, responseSha256: new string('e', 64));
            context.SaveChanges();
            jobId = context.ProcessingJobs.Single(row => row.MeetingId == meeting).Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Ran.ShouldBe([jobId]);
        called.ShouldBeFalse();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Succeeded);
    }

    [Fact]
    public async Task A_job_another_runner_already_took_is_left_alone()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using (var elsewhere = corpus.Open())
        {
            elsewhere.ProcessingJobs.Single(row => row.Id == jobId).Start(When);
            elsewhere.SaveChanges();
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Ran.ShouldBeEmpty();
        run.Left.ShouldBeEmpty();
        called.ShouldBeFalse();

        using var reopened = corpus.Open();
        var job2 = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job2.State.ShouldBe(JobState.Running);
        job2.Attempt.ShouldBe(1);
    }

    [Fact]
    public async Task A_pass_whose_job_was_taken_again_under_it_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        TranscriptionSender send = async (_, _, response, stopping) =>
        {
            using (var elsewhere = corpus.Open())
            {
                var racing = elsewhere.ProcessingJobs.Single(row => row.Id == jobId);
                racing.RecoverAfterRestart();
                racing.Requeue();
                racing.Start(When + Duration.FromSeconds(1));
                elsewhere.SaveChanges();
            }

            await using var body = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort));
            await body.CopyToAsync(response, stopping);
            return body.Length;
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Left.Count.ShouldBe(1);

        using var reopened = corpus.Open();
        var job2 = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job2.State.ShouldBe(JobState.Running);
        job2.Attempt.ShouldBe(2);
    }

    [Fact]
    public async Task A_pass_over_a_corpus_that_will_not_open_says_so_and_does_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        await File.WriteAllBytesAsync(
            corpus.DatabasePath, "not a database"u8.ToArray(), TestContext.Current.CancellationToken);

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, send, TestContext.Current.CancellationToken);

        run.Ran.ShouldBeEmpty();
        run.Left.Count.ShouldBe(1);
        called.ShouldBeFalse();
    }

    [Fact]
    public async Task The_pump_looks_once_before_it_waits()
    {
        using var corpus = new TemporaryCorpus();
        Guid jobId;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job = new MeetingJobs(context, When).Take(meeting);
            context.SaveChanges();
            jobId = job.Id;
        }

        using var stopping = new CancellationTokenSource();

        var pump = JobRunner.RunAsync(
            corpus.Root,
            new TimersNeverFire(),
            FixtureBody(DeepgramFixtures.TwoChannelShort),
            TimeSpan.FromMinutes(10),
            stopping.Token);

        var succeeded = false;
        var waited = Stopwatch.StartNew();

        while (waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            using var reading = corpus.Open();
            if (reading.ProcessingJobs.Single(row => row.Id == jobId).State == JobState.Succeeded)
            {
                succeeded = true;
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }

        await stopping.CancelAsync();
        await pump;

        succeeded.ShouldBeTrue(
            "PumpAsync waited before its first look, so a corpus with due work sat unsent.");
    }

    [Fact]
    public async Task A_pump_that_cannot_take_the_corpus_sends_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using (corpus.OpenMigrated())
        {
        }

        using var holding = RunnerLease.TryTake(corpus.Root);
        holding.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        using var stopping = new CancellationTokenSource();
        stopping.CancelAfter(TimeSpan.FromSeconds(1));

        await JobRunner.RunAsync(
            corpus.Root, TimeProvider.System, send, TimeSpan.FromMilliseconds(50), stopping.Token);

        called.ShouldBeFalse();
    }

    [Fact]
    public async Task A_pump_that_takes_a_corpus_stops_what_a_dead_process_left_running_first()
    {
        using var corpus = new TemporaryCorpus();
        Guid runningJob, pendingJob;

        using (var context = corpus.OpenMigrated())
        {
            var stuck = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            runningJob = RecordedMeetings.Started(context, stuck, When);

            var queued = RecordedMeetings.Recorded(
                context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
            var job = new MeetingJobs(context, When).Take(queued);
            context.SaveChanges();
            pendingJob = job.Id;
        }

        var calls = 0;
        TranscriptionSender send = async (_, _, response, stopping) =>
        {
            Interlocked.Increment(ref calls);
            await using var body = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort));
            await body.CopyToAsync(response, stopping);
            return body.Length;
        };

        using var stopping = new CancellationTokenSource();

        var pump = JobRunner.RunAsync(
            corpus.Root, TimeProvider.System, send, TimeSpan.FromSeconds(30), stopping.Token);

        var settled = false;
        var waited = Stopwatch.StartNew();

        while (waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            using var reading = corpus.Open();
            if (reading.ProcessingJobs.Single(row => row.Id == pendingJob).State == JobState.Succeeded)
            {
                settled = true;
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }

        await stopping.CancelAsync();
        await pump;

        settled.ShouldBeTrue();
        calls.ShouldBe(1);

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == runningJob).State.ShouldBe(JobState.AwaitingUser);
        reopened.ProcessingJobs.Single(row => row.Id == pendingJob).State.ShouldBe(JobState.Succeeded);
    }

    [Fact]
    public async Task Each_job_is_stamped_with_when_its_own_call_began_and_ended()
    {
        using var corpus = new TemporaryCorpus();
        Guid job1Id, job2Id;

        using (var context = corpus.OpenMigrated())
        {
            var first = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var job1 = new MeetingJobs(context, When).Take(first);
            context.SaveChanges();
            job1Id = job1.Id;

            var second = RecordedMeetings.Recorded(
                context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
            var job2 = new MeetingJobs(context, When + Duration.FromSeconds(1)).Take(second);
            context.SaveChanges();
            job2Id = job2.Id;
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var clock = new MovingClock(When.Value);
        var calls = 0;

        TranscriptionSender send = async (_, _, response, stopping) =>
        {
            clock.Advance(TimeSpan.FromSeconds(60));
            var fixture = Interlocked.Increment(ref calls) == 1
                ? DeepgramFixtures.TwoChannelShort
                : DeepgramFixtures.TwoChannelLong;
            await using var body = File.OpenRead(DeepgramFixtures.PathOf(fixture));
            await body.CopyToAsync(response, stopping);
            return body.Length;
        };

        var run = await JobRunner.RunDueAsync(
            lease, clock, send, TestContext.Current.CancellationToken);

        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        var stamped1 = reopened.ProcessingJobs.Single(row => row.Id == job1Id);
        var stamped2 = reopened.ProcessingJobs.Single(row => row.Id == job2Id);

        stamped1.StartedAt.ShouldBe(When);
        stamped1.FinishedAt.ShouldBe(When + Duration.FromSeconds(60));
        stamped2.StartedAt.ShouldBe(When + Duration.FromSeconds(60));
        stamped2.FinishedAt.ShouldBe(When + Duration.FromSeconds(120));
    }

    [Fact]
    public async Task Sending_again_sends_the_job_it_was_handed_and_no_other_due_one()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingA, jobA, meetingB, jobB;

        using (var context = corpus.OpenMigrated())
        {
            meetingA = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            jobA = new MeetingJobs(context, When).Take(meetingA).Id;
            context.SaveChanges();

            meetingB = RecordedMeetings.Recorded(
                context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
            MeetingIntake.ReceiveInto(
                context, meetingB, new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort)), When);
            jobB = QueueDirectly(context, meetingB);
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var run = await JobRunner.SendAgainAsync(
            lease, jobB, When + Duration.FromSeconds(2), TimeProvider.System,
            FixtureBody(DeepgramFixtures.TwoChannelOneVoiceMe), TestContext.Current.CancellationToken);

        run.Ran.ShouldBe([jobB]);

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobA).State.ShouldBe(JobState.Pending);
        reopened.ProcessingJobs.Single(row => row.Id == jobB).State.ShouldBe(JobState.Succeeded);
        reopened.Artifacts.Any(row =>
                row.MeetingId == meetingB
                && row.RelativePath == CorpusFiles.PathFor(meetingB, ResponseVersions.Named(2)))
            .ShouldBeTrue();
    }

    [Fact]
    public async Task A_job_sent_again_that_may_have_been_charged_stops_on_a_person()
    {
        using var corpus = new TemporaryCorpus();
        Guid meeting, job;

        using (var context = corpus.OpenMigrated())
        {
            meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            MeetingIntake.ReceiveInto(
                context, meeting, new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort)), When);
            job = QueueDirectly(context, meeting);
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        TranscriptionSender send = (_, _, _, _) =>
            throw new InvalidOperationException("the socket vanished");

        var run = await JobRunner.SendAgainAsync(
            lease, job, When + Duration.FromSeconds(1), TimeProvider.System, send,
            TestContext.Current.CancellationToken);

        run.Ran.ShouldBe([job]);

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == job).State.ShouldBe(JobState.AwaitingUser);
    }

    [Fact]
    public async Task Sending_again_a_job_that_is_not_waiting_to_be_sent_sends_nothing()
    {
        using var corpus = new TemporaryCorpus();
        Guid job;

        using (var context = corpus.OpenMigrated())
        {
            var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            job = QueueDirectly(context, meeting);
            context.ProcessingJobs.Single(row => row.Id == job).Start(When);
            context.SaveChanges();
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        await Should.ThrowAsync<InvalidOperationException>(() => JobRunner.SendAgainAsync(
            lease, job, When, TimeProvider.System, send, TestContext.Current.CancellationToken));

        called.ShouldBeFalse();
    }

    [Fact]
    public async Task A_queued_summary_comes_back_summarised_with_nothing_pressed()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, jobId) = ArrangeSummarisable(corpus, When);
        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.Extracted(
            Utf8(Accepted(meeting)), "1.0", "opus", null));

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        run.Ran.ShouldBe([jobId]);
        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Succeeded);
    }

    [Fact]
    public async Task A_transcription_filed_under_transcribe_and_summarise_queues_the_summary()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, transcription) = ArrangeTranscribable(corpus, PostRecordingAction.TranscribeAndSummarise);

        var run = await RunTheTranscription(corpus);

        run.Ran.ShouldBe([transcription]);
        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == transcription).State.ShouldBe(JobState.Succeeded);
        var queued = reopened.ProcessingJobs.Single(row => row.MeetingId == meeting && row.Kind == JobKind.Extract);
        queued.State.ShouldBe(JobState.Pending);
    }

    [Fact]
    public async Task A_transcription_filed_under_transcribe_only_queues_nothing()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, _) = ArrangeTranscribable(corpus, PostRecordingAction.Transcribe);

        var run = await RunTheTranscription(corpus);

        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Any(row => row.MeetingId == meeting && row.Kind == JobKind.Extract).ShouldBeFalse();
    }

    [Fact]
    public async Task A_summary_that_cannot_be_queued_leaves_the_transcription_filed()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, transcription) = ArrangeTranscribable(corpus, PostRecordingAction.TranscribeAndSummarise);

        using (var context = corpus.Open())
        {
            context.Database.ExecuteSqlRaw(
                "CREATE TRIGGER refuse_summaries BEFORE INSERT ON processing_jobs WHEN NEW.kind = 'extract' "
                + "BEGIN SELECT RAISE(ABORT, 'no summaries here'); END;");
        }

        var run = await RunTheTranscription(corpus);

        run.Ran.ShouldBe([transcription]);
        run.Left.ShouldHaveSingleItem().ShouldContain("the summary could not be queued");

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == transcription).State.ShouldBe(JobState.Succeeded);
        reopened.ProcessingJobs.Any(row => row.MeetingId == meeting && row.Kind == JobKind.Extract).ShouldBeFalse();
    }

    [Fact]
    public async Task An_accepted_summary_with_a_title_names_a_meeting_nobody_named()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, _) = ArrangeSummarisable(corpus, When);
        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.Extracted(
            Utf8(Accepted(meeting, title: "Lanzamiento de la campana")), "1.0", "opus", null));

        var run = await RunTheSummary(corpus, provider);

        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Lanzamiento de la campana");
    }

    [Fact]
    public async Task A_meeting_somebody_named_keeps_its_name()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, _) = ArrangeSummarisable(corpus, When);

        using (var context = corpus.Open())
        {
            new MeetingRepository(context, TimeProvider.System).Name(meeting, "Mi nombre");
        }

        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.Extracted(
            Utf8(Accepted(meeting, title: "Lanzamiento de la campana")), "1.0", "opus", null));

        var run = await RunTheSummary(corpus, provider);

        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Mi nombre");
    }

    [Fact]
    public async Task A_summary_with_no_title_names_nothing()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, jobId) = ArrangeSummarisable(corpus, When);
        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.Extracted(
            Utf8(Accepted(meeting)), "1.0", "opus", null));

        var run = await RunTheSummary(corpus, provider);

        run.Ran.ShouldBe([jobId]);
        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.Meetings.Single(row => row.Id == meeting).Title.ShouldBeNull();
    }

    [Fact]
    public async Task A_summary_asked_for_again_is_kept_beside_the_one_before()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, firstJob) = ArrangeSummarisable(corpus, When);
        var clock = new MovingClock(When.Value);
        var provider = new FakeSummaries().Answering(
            new SummaryProviderAnswer.Extracted(Utf8(Accepted(meeting)), "1.0", "opus", null),
            new SummaryProviderAnswer.Extracted(
                Utf8(Accepted(meeting, "Se movio la fecha de lanzamiento.")), "1.0", "opus", null));

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        await JobRunner.RunDueAsync(
            lease, clock, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        clock.Advance(TimeSpan.FromMinutes(5));

        using (var context = corpus.Open())
        {
            new MeetingJobs(context, clock).SummariseAgain(meeting);
        }

        await JobRunner.RunDueAsync(
            lease, clock, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        using var reopened = corpus.Open();
        var runs = reopened.ExtractionRuns.Where(row => row.MeetingId == meeting).ToList();
        runs.Count(row => row.AcceptedAt != null).ShouldBe(2);

        var summaries = reopened.Summaries.Where(row => row.MeetingId == meeting).ToList();
        summaries.Count.ShouldBe(2);
        var firstRun = runs.Single(row => row.JobId == firstJob);
        summaries.Single(row => row.ExtractionRunId == firstRun.Id).Abstract
            .ShouldBe("Se decidio la fecha de lanzamiento.");
        reopened.Decisions.Count(row => row.ExtractionRunId == firstRun.Id).ShouldBe(1);

        new MeetingRepository(reopened, clock).Of(meeting).Insights.Abstract
            .ShouldBe("Se movio la fecha de lanzamiento.");
    }

    [Fact]
    public async Task A_pass_sends_the_transcriptions_before_the_summaries()
    {
        using var corpus = new TemporaryCorpus();
        Guid transcribeJob;
        Guid extractJob;

        using (var context = corpus.OpenMigrated())
        {
            var (_, extract) = ArrangeSummarisable(corpus, When);
            extractJob = extract;

            var transcribing = RecordedMeetings.Recorded(
                context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
            transcribeJob = new MeetingJobs(context, When + Duration.FromSeconds(1)).Take(transcribing).Id;
            context.SaveChanges();
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.DidNotAnswer("busy"));

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        run.Ran.ShouldBe([transcribeJob, extractJob]);
        provider.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_summariser_that_does_not_answer_is_tried_again_later_and_then_not_at_all()
    {
        using var corpus = new TemporaryCorpus();
        var (_, jobId) = ArrangeSummarisable(corpus, When);

        var clock = new MovingClock(When.Value);
        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().Answering(
            new SummaryProviderAnswer.DidNotAnswer("first"),
            new SummaryProviderAnswer.DidNotAnswer("second"),
            new SummaryProviderAnswer.DidNotAnswer("third"));

        await JobRunner.RunDueAsync(
            lease, clock, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        using (var reopened = corpus.Open())
        {
            var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
            job.State.ShouldBe(JobState.FailedRetryable);
            job.NextAttemptAt.ShouldBe(When + SummaryJobHandler.RetryDelay(1));
        }

        clock.Advance(SummaryJobHandler.RetryDelay(1).ToTimeSpan());
        await JobRunner.RunDueAsync(
            lease, clock, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        UtcTimestamp secondAttemptAt;
        using (var reopened = corpus.Open())
        {
            var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
            job.State.ShouldBe(JobState.FailedRetryable);
            secondAttemptAt = job.NextAttemptAt!.Value;
        }

        clock.Advance((secondAttemptAt - UtcTimestamp.From(clock.GetUtcNow())).ToTimeSpan());
        await JobRunner.RunDueAsync(
            lease, clock, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        using (var reopened = corpus.Open())
        {
            var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
            job.State.ShouldBe(JobState.FailedPermanent);
            job.Failure.ShouldBe(JobFailure.SummariserFailed);
        }
    }

    [Fact]
    public async Task Without_a_summariser_on_this_machine_the_summary_fails_for_good_at_once()
    {
        using var corpus = new TemporaryCorpus();
        var (_, jobId) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().Answering(
            new SummaryProviderAnswer.NotAvailable("Claude Code was not found on this machine."));

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        run.Left.Count.ShouldBe(1);

        using var reopened = corpus.Open();
        var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job.State.ShouldBe(JobState.FailedPermanent);
        job.Failure.ShouldBe(JobFailure.NoSummariserOnThisMachine);
    }

    [Fact]
    public async Task A_summary_refused_for_a_memory_file_fails_for_good_at_once_and_says_which()
    {
        using var corpus = new TemporaryCorpus();
        var (_, jobId) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().Answering(
            new SummaryProviderAnswer.MemoryInTheWay("A memory file sits above.", @"C:\work\CLAUDE.md"));

        await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        using var reopened = corpus.Open();
        var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job.State.ShouldBe(JobState.FailedPermanent);
        job.Attempt.ShouldBe(1);
        job.Failure.ShouldBe(JobFailure.MemoryFileInTheWay);
    }

    [Fact]
    public async Task A_pass_given_no_summariser_leaves_the_summaries_queued()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, jobId) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var run = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken);

        run.Ran.ShouldBeEmpty();

        using (var reopened = corpus.Open())
        {
            reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Pending);
        }

        var provider = new FakeSummaries().Answering(new SummaryProviderAnswer.Extracted(
            Utf8(Accepted(meeting)), "1.0", "opus", null));

        var later = await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        later.Ran.ShouldBe([jobId]);
    }

    [Fact]
    public async Task Sending_again_sends_only_a_transcription()
    {
        using var corpus = new TemporaryCorpus();
        var (_, extractJob) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var called = false;
        TranscriptionSender send = (_, _, _, _) =>
        {
            called = true;
            return Task.FromResult(0L);
        };

        await Should.ThrowAsync<InvalidOperationException>(() => JobRunner.SendAgainAsync(
            lease, extractJob, When, TimeProvider.System, send, TestContext.Current.CancellationToken));

        called.ShouldBeFalse();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == extractJob).State.ShouldBe(JobState.Pending);
    }

    [Fact]
    public async Task A_summary_somebody_stopped_is_let_go_within_a_look()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, jobId) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().ThatNeverAnswers();

        var pass = JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            using var reading = corpus.Open();
            if (reading.ProcessingJobs.Single(row => row.Id == jobId).State == JobState.Running)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }

        using (var stopping = corpus.OpenMigrated())
        {
            new MeetingJobs(stopping, When).StopSummary(meeting);
            stopping.SaveChanges();
        }

        var run = await pass.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        run.Left.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == jobId).State.ShouldBe(JobState.Cancelled);
    }

    [Fact]
    public async Task A_second_summary_stopped_before_it_ran_is_never_sent()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, firstJob) = ArrangeSummarisable(corpus, When);
        Guid second;

        using (var context = corpus.OpenMigrated())
        {
            var first = context.ProcessingJobs.Single(row => row.Id == firstJob);
            first.Start(When);
            first.Succeed(When);
            context.SaveChanges();

            var work = new MeetingJobs(context, When);
            second = work.SummariseAgain(meeting).Id;
            work.StopSummary(meeting);
        }

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        var provider = new FakeSummaries().Answering(
            new SummaryProviderAnswer.Extracted(Utf8(Accepted(meeting)), "1.0", "opus", null));

        await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);

        provider.Requests.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Single(row => row.Id == second).State.ShouldBe(JobState.Cancelled);
    }

    [Fact]
    public async Task A_summary_the_application_walked_out_of_leaves_the_job_where_a_restart_will_find_it()
    {
        using var corpus = new TemporaryCorpus();
        var (_, jobId) = ArrangeSummarisable(corpus, When);

        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        using var walkingOut = new CancellationTokenSource();
        var provider = new LambdaProvider((_, stopping) =>
        {
            walkingOut.Cancel();
            stopping.ThrowIfCancellationRequested();
            return Task.FromResult<SummaryProviderAnswer>(new SummaryProviderAnswer.DidNotAnswer("unreachable"));
        });

        await Should.ThrowAsync<OperationCanceledException>(() => JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            walkingOut.Token, provider));

        using var reopened = corpus.Open();
        var job = reopened.ProcessingJobs.Single(row => row.Id == jobId);
        job.State.ShouldBe(JobState.Running);
        job.Attempt.ShouldBe(1);
    }

    [Fact]
    public async Task A_transcription_queued_while_a_summary_runs_is_sent_before_the_summary_answers()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, summaryJob) = ArrangeSummarisable(corpus, When);
        var (provider, release) = ASummaryThatWaits(meeting);

        using var stopping = new CancellationTokenSource();
        var pump = JobRunner.RunAsync(
            corpus.Root, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TimeSpan.FromMilliseconds(50), stopping.Token, provider);

        try
        {
            (await StateBecomesAsync(corpus, summaryJob, JobState.Running)).ShouldBeTrue();

            Guid transcription;
            using (var context = corpus.OpenMigrated())
            {
                var second = RecordedMeetings.Recorded(
                    context, SourceProfile.Multichannel, When + Duration.FromSeconds(1));
                transcription = new MeetingJobs(context, When).Take(second).Id;
                context.SaveChanges();
            }

            (await StateBecomesAsync(corpus, transcription, JobState.Succeeded)).ShouldBeTrue(
                "A transcription sat behind a summary that had not answered.");

            using (var reading = corpus.Open())
            {
                reading.ProcessingJobs.Single(row => row.Id == summaryJob).State.ShouldBe(JobState.Running);
            }

            release.SetResult();
            (await StateBecomesAsync(corpus, summaryJob, JobState.Succeeded)).ShouldBeTrue();
        }
        finally
        {
            release.TrySetResult();
            await stopping.CancelAsync();
            await pump;
        }
    }

    [Fact]
    public async Task A_look_while_a_summary_runs_does_not_stop_it()
    {
        using var corpus = new TemporaryCorpus();
        var (meeting, summaryJob) = ArrangeSummarisable(corpus, When);
        var (provider, release) = ASummaryThatWaits(meeting);

        using var stopping = new CancellationTokenSource();
        var pump = JobRunner.RunAsync(
            corpus.Root, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TimeSpan.FromMilliseconds(50), stopping.Token, provider);

        try
        {
            (await StateBecomesAsync(corpus, summaryJob, JobState.Running)).ShouldBeTrue();

            var looked = Stopwatch.StartNew();
            while (looked.Elapsed < TimeSpan.FromSeconds(1))
            {
                using var reading = corpus.Open();
                reading.ProcessingJobs.Single(row => row.Id == summaryJob).State.ShouldBe(JobState.Running);

                await Task.Delay(TimeSpan.FromMilliseconds(25), TestContext.Current.CancellationToken);
            }

            release.SetResult();
            (await StateBecomesAsync(corpus, summaryJob, JobState.Succeeded)).ShouldBeTrue();
        }
        finally
        {
            release.TrySetResult();
            await stopping.CancelAsync();
            await pump;
        }
    }

    private static (LambdaProvider Provider, TaskCompletionSource Release) ASummaryThatWaits(Guid meeting)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new LambdaProvider(async (_, stopping) =>
        {
            await release.Task.WaitAsync(stopping);
            return new SummaryProviderAnswer.Extracted(Utf8(Accepted(meeting)), "1.0", "opus", "session-1");
        });

        return (provider, release);
    }

    private static async Task<bool> StateBecomesAsync(TemporaryCorpus corpus, Guid jobId, JobState state)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            using var reading = corpus.Open();
            if (reading.ProcessingJobs.Single(row => row.Id == jobId).State == state)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
        }

        return false;
    }

    private static (Guid Meeting, Guid JobId) ArrangeSummarisable(TemporaryCorpus corpus, UtcTimestamp createdAt)
    {
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, createdAt,
            ["Este es el primer turno de la reunion.", "Y este es el segundo."],
            responseSha256: new string('a', 64));

        var transcribed = context.ProcessingJobs.Single(
            row => row.MeetingId == meeting && row.Kind == JobKind.Transcribe);
        transcribed.Start(createdAt);
        transcribed.Succeed(createdAt);
        context.SaveChanges();

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/extract", createdAt);
        MeetingRows.Add(context, job);

        return (meeting, job.Id);
    }

    private static (Guid Meeting, Guid JobId) ArrangeTranscribable(TemporaryCorpus corpus, PostRecordingAction settled)
    {
        using var context = corpus.OpenMigrated();
        var meeting = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
        var job = new MeetingJobs(context, When).Take(meeting);
        new CorpusSettings(context).WhenARecordingEnds(settled, When);
        context.SaveChanges();
        return (meeting, job.Id);
    }

    private static async Task<JobRunResult> RunTheTranscription(TemporaryCorpus corpus)
    {
        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        return await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken);
    }

    private static async Task<JobRunResult> RunTheSummary(TemporaryCorpus corpus, ISummaryProvider provider)
    {
        using var lease = RunnerLease.TryTake(corpus.Root);
        lease.ShouldNotBeNull();

        return await JobRunner.RunDueAsync(
            lease, TimeProvider.System, FixtureBody(DeepgramFixtures.TwoChannelShort),
            TestContext.Current.CancellationToken, provider);
    }

    private static JsonNode Accepted(
        Guid meetingId, string theAbstract = "Se decidio la fecha de lanzamiento.", string? title = null) =>
        JsonNode.Parse($$"""
        {
          "schema_version": "1",
          "meeting_id": "{{meetingId}}",
          "abstract": "{{theAbstract}}",
          {{(title is null ? "" : $"\"title\": \"{title}\",")}}
          "summary": "",
          "participants": ["{{MeetingRows.SpeakerLabel}}"],
          "decisions": [
            {
              "statement": "Lanzar el viernes.",
              "evidence": {
                "utterance_ordinal": 0,
                "start_ms": 1000,
                "end_ms": 1500,
                "speaker_label": "{{MeetingRows.SpeakerLabel}}",
                "quoted_text": "primer turno"
              }
            }
          ],
          "actions": [],
          "open_questions": []
        }
        """)!;

    private static byte[] Utf8(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

    private sealed class LambdaProvider(
        Func<ExtractionRequest, CancellationToken, Task<SummaryProviderAnswer>> extract) : ISummaryProvider
    {
        public string Name => "lambda";

        public Task<SummaryAvailability> IsAvailableAsync(CancellationToken stopping) =>
            Task.FromResult(new SummaryAvailability(Availability.Answers, "lambda 1", null));

        public Task<SummaryProviderAnswer> ExtractAsync(ExtractionRequest request, CancellationToken stopping) =>
            extract(request, stopping);

        public Task<SummaryProviderAnswer> AskAsync(Question question, CancellationToken stopping) =>
            throw new InvalidOperationException("No label suggestion is expected here.");
    }

    private static Guid QueueDirectly(CorpusDbContext context, Guid meeting)
    {
        var job = ProcessingJob.Queue(
            Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/{Guid.NewGuid():n}", When);
        context.ProcessingJobs.Add(job);
        context.SaveChanges();
        return job.Id;
    }

    private static TranscriptionSender FixtureBody(string fixture) =>
        async (_, _, response, stopping) =>
        {
            await using var body = File.OpenRead(DeepgramFixtures.PathOf(fixture));
            await body.CopyToAsync(response, stopping);
            return body.Length;
        };

    private sealed class TimersNeverFire : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new DeadTimer();

        private sealed class DeadTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class MovingClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }
}
