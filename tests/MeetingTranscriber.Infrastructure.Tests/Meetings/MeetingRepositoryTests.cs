using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public class MeetingRepositoryTests
{
    private static readonly UtcTimestamp Recorded =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));

    private static readonly TimeProvider Clock =
        new FakeClock(new DateTimeOffset(2026, 8, 19, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_meeting_that_was_only_recorded_reads_with_its_audio_and_nothing_else()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        var read = new MeetingRepository(context, Clock).Of(meeting);

        read.Progress.Stage.ShouldBe(MeetingStage.Recorded);
        read.AudioState.ShouldBe(AudioAvailability.Playable);
        read.Audio.ShouldNotBeNull();
        read.Audio.Exists.ShouldBeTrue();
        read.Insights.Things.ShouldBeEmpty();
        read.Insights.Abstract.ShouldBeNull();
        read.Insights.Wrote.ShouldBe(InsightAuthors.None);
    }

    [Fact]
    public void A_meeting_whose_audio_row_points_at_nothing_offers_no_file_to_play()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, []);

        MeetingRows.Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.Audio,
            Origin = ArtifactKind.Audio.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, "audio.wav"),
            ByteSize = 4,
            Sha256 = new string('a', 64),
            ConfirmedAt = Recorded,
        });

        var read = new MeetingRepository(context, Clock).Of(meeting);

        read.Progress.Stage.ShouldBe(MeetingStage.Recorded);
        read.AudioState.ShouldBe(AudioAvailability.NotWhereTheCorpusSaysItIs);
        read.Audio.ShouldBeNull();
    }

    [Fact]
    public void A_meeting_whose_audio_was_deleted_says_so()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, ["turn 0"]);
        var asked = new MeetingRepository(context, Clock);

        asked.Of(meeting).AudioState.ShouldBe(AudioAvailability.NoneYet);

        context.Meetings.Where(row => row.Id == meeting)
            .ExecuteUpdate(set => set.SetProperty(row => row.AudioRemovedAt, (UtcTimestamp?)Recorded));

        var read = asked.Of(meeting);

        read.AudioState.ShouldBe(AudioAvailability.Removed);
        read.Audio.ShouldBeNull();
    }

    [Fact]
    public void Every_thing_the_ai_left_comes_back_carrying_where_it_was_said()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);
        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: Recorded, "what the meeting was about",
            actionAt: 1, questionAt: 2);

        var read = new MeetingRepository(context, Clock).Of(meeting);
        var left = read.Insights;

        left.Abstract.ShouldBe("what the meeting was about");
        left.Things.Count.ShouldBe(3);
        left.Things.ShouldAllBe(thing => thing.At > Duration.Zero);
        left.Of(InsightKind.Decision).Single().Says.ShouldBe("what the meeting was about");
        left.Of(InsightKind.Action).Single().Says.ShouldBe("what the meeting was about, to do");
        left.Of(InsightKind.Question).Single().Says.ShouldBe("what the meeting was about, unresolved");

        left.Markers.ShouldBe([
            Duration.FromMilliseconds(1_000),
            Duration.FromMilliseconds(2_000),
            Duration.FromMilliseconds(3_000),
        ]);

        left.Things[0].TurnOrdinal.ShouldBe(0);
        left.Things[0].Quoted.ShouldNotBeNullOrWhiteSpace();
        left.Things[0].SpeakerLabel.ShouldBe("ch1:speaker_0");
    }

    [Fact]
    public void A_summarised_meeting_reads_the_summary_s_body()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);
        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: Recorded, "what the meeting was about",
            actionAt: 1, questionAt: 2);

        context.Summaries.Single(row => row.MeetingId == meeting).Body = "the longer account";
        context.SaveChanges();

        var left = new MeetingRepository(context, Clock).Of(meeting).Insights;

        left.Abstract.ShouldBe("what the meeting was about");
        left.Body.ShouldBe("the longer account");
    }

    [Fact]
    public void A_summary_with_no_body_reads_as_none()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);
        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: Recorded, "what the meeting was about",
            actionAt: 1, questionAt: 2);

        context.Summaries.Single(row => row.MeetingId == meeting).Body = "  ";
        context.SaveChanges();

        new MeetingRepository(context, Clock).Of(meeting).Insights.Body.ShouldBeNull();
    }

    [Fact]
    public void An_extraction_nobody_accepted_is_not_read_at_all()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);
        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: null, "what the meeting was about",
            actionAt: 1, questionAt: 2);

        var left = new MeetingRepository(context, Clock).Of(meeting).Insights;

        left.Things.ShouldBeEmpty();
        left.Abstract.ShouldBeNull();
        left.Wrote.Summariser.ShouldBeNull();
    }

    [Fact]
    public void Two_accepted_extractions_show_the_one_accepted_last_and_never_both()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);

        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: Recorded, "the first go",
            actionAt: 1, questionAt: 2);
        MeetingRows.Extracted(
            context,
            meeting,
            UtcTimestamp.From(Recorded.Value.AddHours(1)),
            accepted: UtcTimestamp.From(Recorded.Value.AddHours(1)),
            "the second go",
            actionAt: 1,
            questionAt: 2);

        var left = new MeetingRepository(context, Clock).Of(meeting).Insights;

        left.Abstract.ShouldBe("the second go");
        left.Things.Count.ShouldBe(3);
    }

    [Fact]
    public void The_run_read_is_the_one_accepted_last_even_where_it_was_created_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);

        MeetingRows.Extracted(
            context,
            meeting,
            Recorded,
            accepted: UtcTimestamp.From(Recorded.Value.AddHours(2)),
            "the older run, accepted later",
            actionAt: 1,
            questionAt: 2);
        MeetingRows.Extracted(
            context,
            meeting,
            UtcTimestamp.From(Recorded.Value.AddHours(1)),
            accepted: UtcTimestamp.From(Recorded.Value.AddHours(1)),
            "the newer run, accepted first",
            actionAt: 1,
            questionAt: 2);

        var left = new MeetingRepository(context, Clock).Of(meeting).Insights;

        left.Abstract.ShouldBe("the older run, accepted later");
    }

    private static UtcTimestamp Hour(int hours) => UtcTimestamp.From(Recorded.Value.AddHours(hours));

    [Fact]
    public void Every_summary_a_meeting_was_given_is_offered_newest_first_with_the_one_shown_marked()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, ["turn 0"], root: corpus.Root);

        var older = MeetingRows.Extracted(context, meeting, Hour(1), accepted: Hour(1), "older");
        var newer = MeetingRows.Extracted(context, meeting, Hour(2), accepted: Hour(2), "newer");
        MeetingRows.Extracted(context, meeting, Hour(3), accepted: null, "never accepted");

        var every = new MeetingRepository(context, Clock).Of(meeting).Summaries;

        every.Select(given => given.RunId).ShouldBe([newer, older]);
        every.Select(given => given.IsShown).ShouldBe([true, false]);
        every.Select(given => given.AcceptedAt).ShouldBe([Hour(2), Hour(1)]);
        every[0].WrittenBy.ShouldBe("claude-code");
    }

    [Fact]
    public void An_earlier_summary_put_back_is_read_whole_as_it_was_accepted()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, ["turn 0", "turn 1"], root: corpus.Root);

        var first = MeetingRows.Extracted(
            context, meeting, Hour(1), accepted: Hour(1), "the first go", actionAt: 1, questionAt: 1);
        MeetingRows.Extracted(
            context, meeting, Hour(2), accepted: Hour(2), "the second go", actionAt: 1, questionAt: 1);

        var reading = new MeetingRepository(context, Clock);
        reading.ShowSummary(meeting, first);

        var screen = reading.Of(meeting);

        screen.Insights.Abstract.ShouldBe("the first go");
        screen.Insights.Things.Select(thing => thing.Says)
            .ShouldBe(["the first go", "the first go, to do", "the first go, unresolved"], ignoreOrder: true);
        screen.Insights.Wrote.SummarisedAt.ShouldBe(Hour(1));
        screen.Summaries.Single(given => given.IsShown).RunId.ShouldBe(first);
    }

    [Fact]
    public void A_summary_put_back_is_still_the_one_shown_after_the_corpus_is_opened_again()
    {
        using var corpus = new TemporaryCorpus();
        Guid meeting;
        Guid first;

        using (var context = corpus.OpenMigrated())
        {
            meeting = MeetingRows.Recorded(context, Recorded, ["turn 0"], root: corpus.Root);
            first = MeetingRows.Extracted(context, meeting, Hour(1), accepted: Hour(1), "the first go");
            MeetingRows.Extracted(context, meeting, Hour(2), accepted: Hour(2), "the second go");

            new MeetingRepository(context, Clock).ShowSummary(meeting, first);
        }

        using var reopened = corpus.Open();

        new MeetingRepository(reopened, Clock).Of(meeting).Insights.Abstract.ShouldBe("the first go");
    }

    [Fact]
    public void Putting_a_summary_back_loses_none_of_the_others_and_each_can_be_chosen_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, ["turn 0"], root: corpus.Root);

        var oldest = MeetingRows.Extracted(context, meeting, Hour(1), accepted: Hour(1), "oldest");
        var middle = MeetingRows.Extracted(context, meeting, Hour(2), accepted: Hour(2), "middle");
        var newest = MeetingRows.Extracted(context, meeting, Hour(3), accepted: Hour(3), "newest");

        var minute = 0;
        foreach (var (chosen, abstractIs) in new[] { (oldest, "oldest"), (middle, "middle"), (newest, "newest") })
        {
            minute++;
            var at = new FakeClock(new DateTimeOffset(2026, 8, 19, 12, minute, 0, TimeSpan.Zero));
            var reading = new MeetingRepository(context, at);

            reading.ShowSummary(meeting, chosen);

            var screen = reading.Of(meeting);
            screen.Summaries.Count.ShouldBe(3);
            screen.Summaries.Single(given => given.IsShown).RunId.ShouldBe(chosen);
            screen.Insights.Abstract.ShouldBe(abstractIs);
        }
    }

    [Fact]
    public void A_summary_accepted_after_one_was_put_back_is_the_one_shown()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, ["turn 0"], root: corpus.Root);

        var first = MeetingRows.Extracted(context, meeting, Hour(1), accepted: Hour(1), "the first go");
        MeetingRows.Extracted(context, meeting, Hour(2), accepted: Hour(2), "the second go");

        new MeetingRepository(context, Clock).ShowSummary(meeting, first);
        new MeetingRepository(context, Clock).Of(meeting).Insights.Abstract.ShouldBe("the first go");

        var later = UtcTimestamp.From(Clock.GetUtcNow().AddMinutes(30));
        MeetingRows.Extracted(context, meeting, later, accepted: later, "the third go");

        new MeetingRepository(context, Clock).Of(meeting).Insights.Abstract.ShouldBe("the third go");
    }

    [Fact]
    public void A_meeting_that_arrived_without_a_recording_says_so_rather_than_saying_it_is_lost()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, []);

        MeetingRows.Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, "deepgram.json"),
            ByteSize = 4,
            Sha256 = new string('a', 64),
            ConfirmedAt = Recorded,
        });

        var read = new MeetingRepository(context, Clock).Of(meeting);

        read.Progress.Stage.ShouldBe(MeetingStage.Transcribed);
        read.AudioState.ShouldBe(AudioAvailability.NoneYet);
    }

    [Fact]
    public void Who_transcribed_it_and_who_summarised_it_are_said_with_when()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2"], root: corpus.Root);
        MeetingRows.Transcribed(context, meeting, Recorded, responseSha256: new string('d', 64));
        MeetingRows.Extracted(
            context, meeting, Recorded, accepted: Recorded, "what the meeting was about",
            actionAt: 1, questionAt: 2);

        var wrote = new MeetingRepository(context, Clock).Of(meeting).Insights.Wrote;

        wrote.Transcriber.ShouldBe("deepgram nova-3");
        wrote.TranscribedAt.ShouldBe(Recorded);
        wrote.Summariser.ShouldBe("claude-code");
        wrote.SummarisedAt.ShouldBe(Recorded);
    }

    [Fact]
    public void A_transcription_that_never_came_back_names_nobody()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);
        MeetingRows.Transcribed(context, meeting, Recorded, finished: false);

        var wrote = new MeetingRepository(context, Clock).Of(meeting).Insights.Wrote;

        wrote.Transcriber.ShouldBeNull();
        wrote.TranscribedAt.ShouldBeNull();
    }

    [Fact]
    public void A_meeting_left_without_a_summary_says_which_condition_failed_and_on_which_statement()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);
        var refusal = new ExtractionRefusal(ExtractionCondition.NoEvidence, "decisions[0]", "Lanzar el viernes.");
        MeetingRows.RefusedExtraction(context, meeting, Recorded, refusal);

        var screen = new MeetingRepository(context, Clock).Of(meeting);

        screen.SummaryRefusal.ShouldBe(refusal);
    }

    [Fact]
    public void A_meeting_whose_correction_was_refused_says_what_the_correction_was_refused_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/1", Recorded);
        job.Start(Recorded);
        MeetingRows.Add(context, job);

        var first = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            CreatedAt = Recorded,
        };
        MeetingRows.Add(context, first);
        MeetingRows.Add(context, new ExtractionRunRefusal
        {
            ExtractionRunId = first.Id,
            Ordinal = 0,
            Condition = ExtractionCondition.NoEvidence,
            Path = "decisions[0]",
            Statement = "Lanzar el viernes.",
        });

        var correction = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            CorrectsRunId = first.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            CreatedAt = Recorded,
        };
        MeetingRows.Add(context, correction);
        MeetingRows.Add(context, new ExtractionRunRefusal
        {
            ExtractionRunId = correction.Id,
            Ordinal = 0,
            Condition = ExtractionCondition.CitedAgainElsewhere,
            Path = "actions[0]",
            Statement = "Lanzar el viernes.",
        });

        job.FailPermanently(JobFailure.ExtractionRefused, "refused again", Recorded);
        context.SaveChanges();

        var screen = new MeetingRepository(context, Clock).Of(meeting);

        screen.SummaryRefusal.ShouldBe(
            new ExtractionRefusal(ExtractionCondition.CitedAgainElsewhere, "actions[0]", "Lanzar el viernes."));
    }

    [Fact]
    public void A_meeting_refused_on_a_later_attempt_says_what_that_attempt_was_refused_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/1", Recorded);
        job.Start(Recorded);
        MeetingRows.Add(context, job);

        var later = UtcTimestamp.From(Recorded.Value.AddMinutes(1));

        foreach (var (at, condition) in new[]
        {
            (Recorded, ExtractionCondition.NoEvidence),
            (later, ExtractionCondition.CitedAgainElsewhere),
        })
        {
            var run = new ExtractionRun
            {
                Id = Guid.NewGuid(),
                MeetingId = meeting,
                JobId = job.Id,
                Provider = "claude-code",
                PromptVersion = "1",
                SchemaVersion = "1",
                InputHash = new string('d', 64),
                CreatedAt = at,
            };
            MeetingRows.Add(context, run);
            MeetingRows.Add(context, new ExtractionRunRefusal
            {
                ExtractionRunId = run.Id,
                Ordinal = 0,
                Condition = condition,
                Path = "decisions[0]",
                Statement = "Lanzar el viernes.",
            });
        }

        job.FailPermanently(JobFailure.ExtractionRefused, "refused", later);
        context.SaveChanges();

        var screen = new MeetingRepository(context, Clock).Of(meeting);

        screen.SummaryRefusal.ShouldBe(
            new ExtractionRefusal(ExtractionCondition.CitedAgainElsewhere, "decisions[0]", "Lanzar el viernes."));
    }

    [Fact]
    public void Deleting_a_meeting_takes_a_refused_run_and_its_correction_together()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);

        var job = ProcessingJob.Queue(Guid.NewGuid(), meeting, JobKind.Extract, $"{meeting}/1", Recorded);
        job.Start(Recorded);
        MeetingRows.Add(context, job);

        var first = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            CreatedAt = Recorded,
        };
        MeetingRows.Add(context, first);

        var correction = new ExtractionRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            JobId = job.Id,
            CorrectsRunId = first.Id,
            Provider = "claude-code",
            PromptVersion = "1",
            SchemaVersion = "1",
            InputHash = new string('d', 64),
            CreatedAt = Recorded,
        };
        MeetingRows.Add(context, correction);

        Sql.Execute(context, $"DELETE FROM meetings WHERE id = '{meeting.ToString().ToUpperInvariant()}';");

        Sql.Scalar(context, "SELECT count(*) FROM extraction_runs;").ShouldBe(0L);
    }

    [Fact]
    public void A_meeting_that_has_a_summary_says_nothing_about_an_attempt_that_was_refused()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);
        MeetingRows.RefusedExtraction(
            context, meeting, Recorded, new ExtractionRefusal(ExtractionCondition.NoEvidence, "decisions[0]", null));

        var later = UtcTimestamp.From(Recorded.Value.AddSeconds(1));
        MeetingRows.Extracted(context, meeting, later, accepted: later, "what the meeting was about");

        var screen = new MeetingRepository(context, Clock).Of(meeting);

        screen.SummaryRefusal.ShouldBeNull();
    }

    [Fact]
    public void A_refused_second_summary_leaves_the_first_on_screen_and_says_what_it_was_refused_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0"], responseSha256: new string('a', 64), root: corpus.Root);
        var first = UtcTimestamp.From(Recorded.Value.AddSeconds(1));
        MeetingRows.Extracted(context, meeting, first, accepted: first, "what the meeting was about");
        context.ProcessingJobs.Single(row => row.Kind == JobKind.Extract).Start(first);
        context.ProcessingJobs.Single(row => row.Kind == JobKind.Extract).Succeed(first);
        context.SaveChanges();

        var later = UtcTimestamp.From(Recorded.Value.AddSeconds(2));
        MeetingRows.RefusedExtraction(
            context, meeting, later, new ExtractionRefusal(ExtractionCondition.NoEvidence, "decisions[0]", null));

        var screen = new MeetingRepository(context, Clock).Of(meeting);

        screen.Progress.Stage.ShouldBe(MeetingStage.Summarised);
        screen.Insights.Abstract.ShouldBe("what the meeting was about");
        screen.SummaryRefusal.ShouldBe(
            new ExtractionRefusal(ExtractionCondition.NoEvidence, "decisions[0]", null));
        screen.Progress.Failed.ShouldBe(JobFailure.ExtractionRefused);
    }

    [Fact]
    public void A_citation_opens_the_turns_around_the_one_it_anchors_on()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context,
            Recorded,
            [.. Enumerable.Range(0, 10).Select(ordinal => $"turn {ordinal}")],
            root: corpus.Root);

        var around = new MeetingRepository(context, Clock).Around(meeting, 5);

        around.Select(turn => turn.Ordinal).ShouldBe([3, 4, 5, 6, 7]);
    }

    [Fact]
    public void A_citation_at_the_start_of_a_meeting_opens_what_there_is()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1"], root: corpus.Root);

        new MeetingRepository(context, Clock).Around(meeting, 0)
            .Select(turn => turn.Ordinal)
            .ShouldBe([0, 1]);
    }

    [Fact]
    public void A_meeting_whose_turns_were_never_produced_opens_nothing_and_does_not_refuse()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        new MeetingRepository(context, Clock).Around(meeting, 4).ShouldBeEmpty();
    }

    [Fact]
    public void A_name_typed_here_reaches_the_row_and_the_recovery_card()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        new MeetingRepository(context, Clock).Name(meeting, "Entrevista — Marina Robles");

        context.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Entrevista — Marina Robles");

        var card = MeetingManifest.Read(
            CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(meeting, MeetingManifest.FileName)));

        card.Title.ShouldBe("Entrevista — Marina Robles");
    }

    [Fact]
    public void A_name_somebody_cleared_leaves_the_meeting_reading_as_one_nobody_named()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);
        var reading = new MeetingRepository(context, Clock);

        reading.Name(meeting, "something");
        reading.Name(meeting, "   ");

        context.Meetings.Single(row => row.Id == meeting).Title.ShouldBeNull();
    }

    [Fact]
    public void A_name_is_taken_as_typed_without_the_space_around_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        new MeetingRepository(context, Clock).Name(meeting, "  Llamada con proveedor  ");

        context.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Llamada con proveedor");
    }

    [Fact]
    public void Naming_a_meeting_what_it_is_already_called_writes_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);
        var reading = new MeetingRepository(context, Clock);

        reading.Name(meeting, "Llamada");
        var after = context.Meetings.Single(row => row.Id == meeting).UpdatedAt;

        reading.Name(meeting, "Llamada");

        context.Meetings.Single(row => row.Id == meeting).UpdatedAt.ShouldBe(after);
    }

    [Fact]
    public void Naming_if_nobody_has_leaves_a_named_meeting_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);
        var reading = new MeetingRepository(context, Clock);

        reading.Name(meeting, "Llamada");

        reading.NameIfUntitled(meeting, "Lanzamiento").ShouldBeFalse();
        context.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Llamada");
    }

    [Fact]
    public void Naming_if_nobody_has_writes_the_recovery_card()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        new MeetingRepository(context, Clock).NameIfUntitled(meeting, " Lanzamiento ").ShouldBeTrue();

        context.Meetings.Single(row => row.Id == meeting).Title.ShouldBe("Lanzamiento");
        MeetingManifest.Read(
                CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(meeting, MeetingManifest.FileName)))
            .Title.ShouldBe("Lanzamiento");
    }

    [Fact]
    public void A_meeting_this_corpus_does_not_hold_is_refused_by_name()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var reading = new MeetingRepository(context, Clock);
        var nobody = Guid.NewGuid();

        Should.Throw<MeetingStageException>(() => reading.Of(nobody));
        Should.Throw<MeetingStageException>(() => reading.Name(nobody, "anything"));
    }

    [Fact]
    public void Turns_between_two_offsets_are_the_ones_said_in_that_stretch()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2", "turn 3"], root: corpus.Root);

        var reading = new MeetingRepository(context, Clock);

        var stretch = reading.Between(
            meeting, Duration.FromMilliseconds(2_000), Duration.FromMilliseconds(4_000), 10);

        stretch.Select(turn => turn.Ordinal).ShouldBe([1, 2]);

        var before = reading.Between(meeting, Duration.Zero, Duration.FromMilliseconds(2_000), 10);
        var after = reading.Between(
            meeting, Duration.FromMilliseconds(2_000), Duration.FromMilliseconds(10_000), 10);

        before.Select(turn => turn.Ordinal).ShouldBe([0]);
        after.Select(turn => turn.Ordinal).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void A_stretch_longer_than_the_bound_comes_back_as_its_first_turns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(
            context, Recorded, ["turn 0", "turn 1", "turn 2", "turn 3"], root: corpus.Root);

        new MeetingRepository(context, Clock)
            .Between(meeting, Duration.Zero, Duration.FromMilliseconds(10_000), 2)
            .Select(turn => turn.Ordinal)
            .ShouldBe([0, 1]);
    }

    [Fact]
    public void A_transcript_says_which_response_its_turns_were_projected_from()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        var produced = new string('7', 64);
        MeetingRows.Transcribed(context, meeting, Recorded, produced);

        MeetingRows.Add(context, new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, ResponseVersions.Named(2)),
            ByteSize = 4,
            Sha256 = new string('8', 64),
            ConfirmedAt = UtcTimestamp.From(Recorded.Value.AddHours(2)),
        });

        new MeetingRepository(context, Clock).TranscribedFrom(meeting).ShouldBe(produced);
    }

    [Fact]
    public void A_meeting_with_no_paid_response_behind_it_names_none()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, Recorded, [], root: corpus.Root);

        new MeetingRepository(context, Clock).TranscribedFrom(meeting).ShouldBeNull();
    }

    private sealed class FakeClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
