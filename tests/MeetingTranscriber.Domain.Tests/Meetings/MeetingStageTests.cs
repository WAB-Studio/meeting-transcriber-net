using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Tests.Meetings;

public class MeetingStageTests
{
    private static readonly UtcTimestamp Noon =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));

    private static readonly Guid TheMeeting = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void Every_stage_says_what_the_application_would_do_next()
    {
        foreach (var stage in Enum.GetValues<MeetingStage>())
        {
            Should.NotThrow(() => stage.Offers());
        }
    }

    [Fact]
    public void A_stage_the_enum_does_not_have_is_not_guessed_at()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ((MeetingStage)99).Offers());
    }

    [Fact]
    public void Every_standing_says_whether_the_action_can_be_taken_and_whether_it_can_be_left()
    {
        foreach (var standing in Enum.GetValues<StageStanding>())
        {
            Should.NotThrow(() => standing.CanStart());
            Should.NotThrow(() => standing.CanDecline());
        }

        Should.Throw<ArgumentOutOfRangeException>(() => ((StageStanding)99).CanStart());
        Should.Throw<ArgumentOutOfRangeException>(() => ((StageStanding)99).CanDecline());
    }

    public static TheoryData<MeetingStage, StageStanding> EveryStageAtEveryStanding()
    {
        var all = new TheoryData<MeetingStage, StageStanding>();

        foreach (var stage in Enum.GetValues<MeetingStage>())
        {
            foreach (var standing in Enum.GetValues<StageStanding>())
            {
                all.Add(stage, standing);
            }
        }

        return all;
    }

    [Theory]
    [MemberData(nameof(EveryStageAtEveryStanding))]
    public void A_summary_may_be_stopped_while_it_runs_and_a_second_one_while_it_waits(
        MeetingStage stage, StageStanding standing)
    {
        var owed = new MeetingProgress(TheMeeting, stage, standing);

        var aFirstSummary = stage.Offers() is JobKind.Extract && standing is StageStanding.Running;
        var aSecondOne = stage.Offers() is null
            && stage.OffersAgain() is JobKind.Extract
            && standing is StageStanding.Running or StageStanding.Underway;

        owed.CanStop.ShouldBe(aFirstSummary || aSecondOne);
    }

    public static TheoryData<JobState[]> SetsOfSecondSummaryJobs() => new()
    {
        { [JobState.Pending] },
        { [JobState.Running] },
        { [JobState.Running, JobState.Pending] },
        { [JobState.FailedRetryable] },
        { [JobState.Cancelled] },
        { [JobState.FailedPermanent] },
        { [JobState.Cancelled, JobState.Pending] },
        { [] },
    };

    [Theory]
    [MemberData(nameof(SetsOfSecondSummaryJobs))]
    public void A_second_summary_reads_the_queue_the_way_a_first_one_does(JobState[] states)
    {
        var first = In(JobKind.Extract, JobState.Succeeded);
        var jobs = states.Select(state => In(JobKind.Extract, state)).Prepend(first).ToArray();

        var asked = MeetingStageExtensions.StandingOf(states);
        var expected = asked is StageStanding.Running or StageStanding.Underway ? asked : StageStanding.NothingToDo;

        MeetingProgress.Of(TheMeeting, Summarised, jobs).Standing.ShouldBe(expected);
    }

    [Fact]
    public void A_second_summary_waiting_to_run_is_not_something_to_leave()
    {
        var owed = MeetingProgress.Of(TheMeeting, Summarised, [In(JobKind.Extract, JobState.Succeeded), Job(JobKind.Extract)]);

        owed.Standing.ShouldBe(StageStanding.Underway);
        owed.CanDecline.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_the_application_offers_is_work_it_could_do_for_nothing()
    {
        var offered = Enum.GetValues<MeetingStage>()
            .Select(stage => stage.Offers())
            .OfType<JobKind>()
            .ToHashSet();

        offered.ShouldNotContain(JobKind.Render);
        offered.ShouldBe([JobKind.Transcribe, JobKind.Extract], ignoreOrder: true);
    }

    [Fact]
    public void A_meeting_with_no_audio_yet_is_never_offered_for_transcription()
    {
        var owed = Owed([]);

        owed.Stage.ShouldBe(MeetingStage.Recording);
        owed.Next.ShouldBeNull();
        owed.CanStart.ShouldBeFalse();
        owed.CanDecline.ShouldBeFalse();
        owed.IsOwed.ShouldBeFalse();
        owed.Standing.ShouldBe(StageStanding.NothingToDo);
    }

    [Fact]
    public void A_recorded_meeting_is_owed_a_transcription()
    {
        var owed = Owed([ArtifactKind.Audio]);

        owed.Stage.ShouldBe(MeetingStage.Recorded);
        owed.Next.ShouldBe(JobKind.Transcribe);
        owed.Standing.ShouldBe(StageStanding.Offered);
        owed.CanStart.ShouldBeTrue();
        owed.CanDecline.ShouldBeTrue();
        owed.IsOwed.ShouldBeTrue();
    }

    [Fact]
    public void A_transcribed_meeting_is_owed_a_summary()
    {
        var owed = Owed([ArtifactKind.Audio, ArtifactKind.DeepgramResponse]);

        owed.Stage.ShouldBe(MeetingStage.Transcribed);
        owed.Next.ShouldBe(JobKind.Extract);
        owed.IsOwed.ShouldBeTrue();
    }

    [Fact]
    public void Every_stage_says_what_it_may_be_asked_for_again()
    {
        foreach (var stage in Enum.GetValues<MeetingStage>())
        {
            Should.NotThrow(() => stage.OffersAgain());
        }

        Should.Throw<ArgumentOutOfRangeException>(() => ((MeetingStage)99).OffersAgain());
    }

    [Fact]
    public void A_summarised_meeting_may_be_asked_for_another_summary()
    {
        MeetingStage.Summarised.OffersAgain().ShouldBe(JobKind.Extract);
        Owed([ArtifactKind.Audio, ArtifactKind.DeepgramResponse, ArtifactKind.Extraction])
            .CanRerun.ShouldBeTrue();
    }

    [Theory]
    [InlineData(MeetingStage.Recording)]
    [InlineData(MeetingStage.Recorded)]
    [InlineData(MeetingStage.Transcribed)]
    public void A_meeting_not_yet_summarised_is_never_asked_for_a_summary_again(MeetingStage stage)
    {
        stage.OffersAgain().ShouldBeNull();
        new MeetingProgress(TheMeeting, stage, StageStanding.NothingToDo).CanRerun.ShouldBeFalse();
    }

    private static readonly ArtifactKind[] Summarised =
        [ArtifactKind.Audio, ArtifactKind.DeepgramResponse, ArtifactKind.Extraction];

    [Fact]
    public void A_second_summary_asked_for_is_underway_and_then_running_and_never_owed()
    {
        var second = Job(JobKind.Extract);
        var queued = MeetingProgress.Of(TheMeeting, Summarised, [second]);

        queued.Standing.ShouldBe(StageStanding.Underway);
        queued.IsOwed.ShouldBeFalse();
        queued.CanRerun.ShouldBeFalse();
        queued.CanStop.ShouldBeTrue();

        second.Start(Noon);
        var running = MeetingProgress.Of(TheMeeting, Summarised, [second]);

        running.Standing.ShouldBe(StageStanding.Running);
        running.IsOwed.ShouldBeFalse();
        running.CanStop.ShouldBeTrue();
        running.CanRerun.ShouldBeFalse();
    }

    [Fact]
    public void A_second_summary_that_failed_says_why_and_may_be_asked_for_again()
    {
        var first = Job(JobKind.Extract);
        first.Start(Noon);
        first.Succeed(Noon);

        var second = ProcessingJob.Queue(
            Guid.NewGuid(), TheMeeting, JobKind.Extract, "second", Noon + Duration.FromSeconds(60));
        second.Start(Noon + Duration.FromSeconds(61));
        second.FailPermanently(JobFailure.ExtractionRefused, "refused", Noon + Duration.FromSeconds(62));

        var owed = MeetingProgress.Of(TheMeeting, Summarised, [first, second]);

        owed.Failed.ShouldBe(JobFailure.ExtractionRefused);
        owed.CanRerun.ShouldBeTrue();
        owed.IsOwed.ShouldBeFalse();
    }

    [Fact]
    public void A_summarised_meeting_whose_newest_summary_landed_carries_no_failure()
    {
        var failed = Job(JobKind.Extract);
        failed.Start(Noon);
        failed.FailPermanently(JobFailure.ExtractionRefused, "refused", Noon);

        var landed = ProcessingJob.Queue(
            Guid.NewGuid(), TheMeeting, JobKind.Extract, "later", Noon + Duration.FromSeconds(60));
        landed.Start(Noon + Duration.FromSeconds(61));
        landed.Succeed(Noon + Duration.FromSeconds(62));

        MeetingProgress.Of(TheMeeting, Summarised, [failed, landed]).Failed.ShouldBeNull();
    }

    [Fact]
    public void A_summarised_meeting_stopped_on_a_person_is_not_asked_for_another_summary()
    {
        var uncertain = In(JobKind.Extract, JobState.AwaitingUser);

        var owed = MeetingProgress.Of(TheMeeting, Summarised, [uncertain]);

        owed.Standing.ShouldBe(StageStanding.AwaitingUser);
        owed.CanRerun.ShouldBeFalse();
    }

    [Fact]
    public void A_summarised_meeting_is_owed_nothing_and_offers_nothing()
    {
        var owed = Owed([ArtifactKind.Audio, ArtifactKind.DeepgramResponse, ArtifactKind.Extraction]);

        owed.Stage.ShouldBe(MeetingStage.Summarised);
        owed.Next.ShouldBeNull();
        owed.Standing.ShouldBe(StageStanding.NothingToDo);
        owed.CanStart.ShouldBeFalse();
        owed.CanDecline.ShouldBeFalse();
        owed.IsOwed.ShouldBeFalse();
    }

    [Fact]
    public void The_rendered_files_move_a_meeting_nowhere()
    {
        var owed = Owed([ArtifactKind.Audio, ArtifactKind.Transcript, ArtifactKind.Utterances, ArtifactKind.Summary]);

        owed.Stage.ShouldBe(MeetingStage.Recorded);
        owed.Next.ShouldBe(JobKind.Transcribe);
    }

    [Fact]
    public void A_meeting_that_arrived_already_summarised_is_not_offered_the_stage_underneath()
    {
        var owed = Owed([ArtifactKind.Audio, ArtifactKind.Extraction]);

        owed.Stage.ShouldBe(MeetingStage.Summarised);
        owed.Next.ShouldBeNull();
    }

    [Fact]
    public void A_transcription_whose_job_landed_is_not_offered_again_because_its_file_is_missing()
    {
        var landed = Job(JobKind.Transcribe);
        landed.Start(Noon);
        landed.Succeed(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [landed]);

        owed.Stage.ShouldBe(MeetingStage.Transcribed);
        owed.Next.ShouldBe(JobKind.Extract);
    }

    [Fact]
    public void A_stage_with_work_queued_cannot_be_asked_for_again_and_can_still_be_left()
    {
        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [Job(JobKind.Transcribe)]);

        owed.Standing.ShouldBe(StageStanding.Underway);
        owed.CanStart.ShouldBeFalse();
        owed.CanDecline.ShouldBeTrue();
        owed.IsOwed.ShouldBeFalse();
    }

    [Fact]
    public void A_stage_whose_work_has_been_sent_can_neither_be_asked_for_again_nor_left()
    {
        var sent = Job(JobKind.Transcribe);
        sent.Start(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [sent]);

        owed.Standing.ShouldBe(StageStanding.Running);
        owed.CanStart.ShouldBeFalse();
        owed.CanDecline.ShouldBeFalse();
    }

    [Fact]
    public void Work_sent_is_shown_over_work_queued_beside_it()
    {
        var running = Job(JobKind.Transcribe);
        running.Start(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [running, Job(JobKind.Transcribe)]);

        owed.Standing.ShouldBe(StageStanding.Running);
    }

    [Fact]
    public void A_stage_stopped_on_a_person_is_said_so_and_offers_no_press()
    {
        var uncertain = Job(JobKind.Transcribe);
        uncertain.Start(Noon);
        uncertain.RecoverAfterRestart().ShouldBeTrue();

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [uncertain]);

        owed.Standing.ShouldBe(StageStanding.AwaitingUser);
        owed.IsAwaitingUser.ShouldBeTrue();
        owed.CanStart.ShouldBeFalse();

        owed.CanDecline.ShouldBeFalse();
    }

    [Fact]
    public void A_meeting_stopped_on_a_person_says_so_whatever_stage_it_is_at()
    {
        var interrupted = Job(JobKind.Capture);
        interrupted.Start(Noon);
        interrupted.RecoverAfterRestart().ShouldBeTrue();

        var owed = MeetingProgress.Of(TheMeeting, [], [interrupted]);

        owed.Stage.ShouldBe(MeetingStage.Recording);
        owed.IsAwaitingUser.ShouldBeTrue();
        owed.CanStart.ShouldBeFalse();
    }

    [Fact]
    public void An_unsettled_charge_on_a_stage_already_passed_still_withholds_the_next_one()
    {
        var uncertain = Job(JobKind.Transcribe);
        uncertain.Start(Noon);
        uncertain.RecoverAfterRestart();

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio, ArtifactKind.DeepgramResponse], [uncertain]);

        owed.Stage.ShouldBe(MeetingStage.Transcribed);
        owed.Standing.ShouldBe(StageStanding.AwaitingUser);
        owed.CanStart.ShouldBeFalse();
    }

    [Fact]
    public void A_stage_whose_attempt_failed_for_good_is_owed_and_offered_exactly_as_before()
    {
        var lost = Job(JobKind.Transcribe);
        lost.Start(Noon);
        lost.FailPermanently(JobFailure.KeyRefused, "Deepgram would not accept this machine's key.", Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [lost]);

        owed.Standing.ShouldBe(StageStanding.Offered);
        owed.CanStart.ShouldBeTrue();
        owed.IsOwed.ShouldBeTrue();
        owed.Failed.ShouldBe(JobFailure.KeyRefused);
    }

    [Fact]
    public void A_failure_an_answer_came_after_is_not_said_again()
    {
        var failed = ProcessingJob.Queue(Guid.NewGuid(), TheMeeting, JobKind.Transcribe, "a", Noon);
        failed.Start(Noon);
        failed.FailPermanently(JobFailure.KeyRefused, "Deepgram would not accept this machine's key.", Noon);

        var pending = ProcessingJob.Queue(
            Guid.NewGuid(), TheMeeting, JobKind.Transcribe, "b", Noon + Duration.FromSeconds(60));

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [failed, pending]);

        owed.Failed.ShouldBeNull();
    }

    [Fact]
    public void A_failure_of_another_kind_is_not_the_stages()
    {
        var strayed = Job(JobKind.Extract);
        strayed.Start(Noon);
        strayed.FailPermanently(JobFailure.OutOfCredit, "an extraction failed", Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [strayed]);

        owed.Stage.ShouldBe(MeetingStage.Recorded);
        owed.Next.ShouldBe(JobKind.Transcribe);
        owed.Failed.ShouldBeNull();
    }

    [Fact]
    public void A_declined_stage_stays_where_it_was_and_keeps_its_action()
    {
        var declined = Job(JobKind.Transcribe);
        declined.Cancel(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [declined]);

        owed.Stage.ShouldBe(MeetingStage.Recorded);
        owed.Next.ShouldBe(JobKind.Transcribe);
        owed.Standing.ShouldBe(StageStanding.Declined);
        owed.CanStart.ShouldBeTrue();
        owed.IsOwed.ShouldBeFalse();
    }

    [Fact]
    public void A_stage_declined_and_then_taken_reads_as_underway_rather_than_as_declined()
    {
        var declined = Job(JobKind.Transcribe);
        declined.Cancel(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [declined, Job(JobKind.Transcribe)]);

        owed.Standing.ShouldBe(StageStanding.Underway);
    }

    [Fact]
    public void An_uncertain_charge_is_shown_over_anything_else_that_is_also_true()
    {
        var uncertain = Job(JobKind.Transcribe);
        uncertain.Start(Noon);
        uncertain.RecoverAfterRestart();

        var declined = Job(JobKind.Transcribe);
        declined.Cancel(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [uncertain, declined, Job(JobKind.Transcribe)]);

        owed.Standing.ShouldBe(StageStanding.AwaitingUser);
    }

    [Fact]
    public void Waiting_on_somebody_is_exactly_the_job_row_a_query_can_look_for()
    {
        var looksFor = MeetingProgress.IsJobAwaitingUser.Compile();

        foreach (var state in Enum.GetValues<JobState>())
        {
            foreach (var kind in new[] { JobKind.Transcribe, JobKind.Capture })
            {
                var job = In(kind, state);

                MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [job])
                    .IsAwaitingUser
                    .ShouldBe(looksFor(job), $"a {kind} job in {state}");
            }
        }
    }

    [Fact]
    public void A_job_of_another_stage_says_nothing_about_this_one()
    {
        var declinedSummary = Job(JobKind.Extract);
        declinedSummary.Cancel(Noon);

        var owed = MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [declinedSummary]);

        owed.Next.ShouldBe(JobKind.Transcribe);
        owed.Standing.ShouldBe(StageStanding.Offered);
    }

    [Fact]
    public void Another_meetings_jobs_are_refused_rather_than_read()
    {
        var elsewhere = ProcessingJob.Queue(
            Guid.NewGuid(), Guid.NewGuid(), JobKind.Transcribe, "somewhere/1", Noon);

        Should.Throw<ArgumentException>(
            () => MeetingProgress.Of(TheMeeting, [ArtifactKind.Audio], [elsewhere]));
    }

    private static MeetingProgress Owed(ArtifactKind[] artifacts) => MeetingProgress.Of(TheMeeting, artifacts, []);

    private static ProcessingJob Job(JobKind kind) =>
        ProcessingJob.Queue(Guid.NewGuid(), TheMeeting, kind, $"{TheMeeting}/{Guid.NewGuid()}", Noon);

    private static ProcessingJob In(JobKind kind, JobState state)
    {
        var job = Job(kind);

        switch (state)
        {
            case JobState.Pending:
                break;
            case JobState.Cancelled:
                job.Cancel(Noon);
                break;
            case JobState.Running:
                job.Start(Noon);
                break;
            case JobState.AwaitingUser:
                job.Start(Noon);
                job.AwaitUser("a restart found it running");
                break;
            case JobState.Succeeded:
                job.Start(Noon);
                job.Succeed(Noon);
                break;
            case JobState.FailedRetryable:
                job.Start(Noon);
                job.FailRetryable("the provider was busy", Noon);
                break;
            case JobState.FailedPermanent:
                job.Start(Noon);
                job.FailPermanently(JobFailure.RequestRefused, "the audio is not something the provider accepts", Noon);
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(state), state, "No way to put a job in this state.");
        }

        job.State.ShouldBe(state);
        return job;
    }
}
