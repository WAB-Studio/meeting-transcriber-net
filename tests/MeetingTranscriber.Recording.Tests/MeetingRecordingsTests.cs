using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording.Tests;

public sealed class MeetingRecordingsTests : IDisposable
{
    private readonly TemporaryCorpus corpus = new();
    private readonly UtcTimestamp now = UtcTimestamp.Parse("2026-08-18T09:30:00.000Z");

    [Fact]
    public void A_meeting_and_its_folder_exist_before_any_of_it_is_captured()
    {
        using var context = corpus.OpenMigrated();

        using var prepared = MeetingRecordings.Open(context, "es", now);

        prepared.MeetingId.ShouldNotBe(Guid.Empty);
        prepared.Spool.Exists.ShouldBeTrue();

        prepared.Spool.GetFiles().Select(file => file.Name).ShouldBe([CaptureMark.FileName]);

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();

        meeting.Id.ShouldBe(prepared.MeetingId);
        meeting.StartedAt.ShouldBe(now);
        meeting.CreatedAt.ShouldBe(now);
        meeting.SourceProfile.ShouldBe(CapturedAudio.Profile);
        meeting.Language.ShouldBe("es");
        meeting.LifecycleState.ShouldBe(LifecycleState.Active);
        meeting.Duration.ShouldBeNull();
    }

    [Fact]
    public void A_press_holds_the_folder_it_just_made()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);

        CaptureMark.IsHeldIn(prepared.Spool).ShouldBeTrue();
    }

    [Fact]
    public void A_claim_handed_on_outlives_the_press_that_made_it()
    {
        using var context = corpus.OpenMigrated();
        var prepared = MeetingRecordings.Open(context, "es", now);

        using var claim = prepared.HandTheClaimOn();
        prepared.Dispose();

        CaptureMark.IsHeldIn(prepared.Spool).ShouldBeTrue();
    }

    [Fact]
    public void A_claim_is_handed_on_once_and_never_twice()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);

        using var claim = prepared.HandTheClaimOn();

        Should.Throw<InvalidOperationException>(() => prepared.HandTheClaimOn());
    }

    [Fact]
    public void A_meeting_is_identified_without_a_title_or_anything_a_provider_says()
    {
        using var context = corpus.OpenMigrated();

        using var first = MeetingRecordings.Open(context, "es", now);
        using var second = MeetingRecordings.Open(context, "es", now);

        second.MeetingId.ShouldNotBe(first.MeetingId);
        second.Spool.FullName.ShouldNotBe(first.Spool.FullName);
        context.Meetings.ShouldAllBe(meeting => meeting.Title == null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_run_says_what_the_recording_said_fed_each_channel(bool followedAProgram)
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "en", now);

        var card = new SpoolCard(
            prepared.MeetingId,
            Guid.NewGuid(),
            now,
            CapturedAudio.Profile,
            followedAProgram ? CaptureMode.OneProgram : CaptureMode.WholeMachine,
            [
                new SpooledSource(
                    AudioChannel.Loopback,
                    followedAProgram ? "Teams (4120)" : "everything this machine plays",
                    null),
                new SpooledSource(AudioChannel.Microphone, "Headset", "{0.0.1.00000000}.{mic}"),
            ]);

        var run = MeetingRecordings.Began(context, card);

        run.Id.ShouldBe(card.CaptureRunId);
        run.MeetingId.ShouldBe(prepared.MeetingId);
        run.StartedAt.ShouldBe(now);
        run.MeDeviceName.ShouldBe("Headset");
        run.SampleRate.ShouldBe(CapturedAudio.SampleRate);
        run.ChannelCount.ShouldBe(CapturedAudio.ChannelCount);

        if (followedAProgram)
        {
            run.OthersCaptureMode.ShouldBe(CaptureMode.OneProgram);
            run.OthersProcess.ShouldBe("Teams (4120)");
        }
        else
        {
            run.OthersCaptureMode.ShouldBe(CaptureMode.WholeMachine);
            run.OthersProcess.ShouldBeNull();
        }
    }

    [Fact]
    public void Stopping_leaves_the_meeting_with_its_audio_and_its_length()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 3);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        var run = MeetingRecordings.Began(context, card);

        var stoppedAt = now + Duration.FromSeconds(3);
        var finished = MeetingRecordings.Finish(context, prepared.MeetingId, stoppedAt);

        finished.Length.Milliseconds.ShouldBeInRange(2_950, 3_050);
        finished.Audio.Kind.ShouldBe(ArtifactKind.Audio);
        finished.Audio.Origin.ShouldBe(ArtifactOrigin.Source);
        finished.Audio.RelativePath.ShouldBe($"meetings/{prepared.MeetingId}/audio.wav");

        var written = CorpusFiles.Locate(corpus.Root, finished.Audio.RelativePath);
        written.Exists.ShouldBeTrue();
        finished.Audio.Sha256.ShouldBe(CorpusFiles.Sha256Of(written));
        finished.Audio.ByteSize.ShouldBe(written.Length);

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();
        meeting.Duration.ShouldBe(finished.Length);

        reopened.CaptureRuns.Single().Id.ShouldBe(run.Id);
        reopened.CaptureRuns.Single().FinishedAt.ShouldBe(stoppedAt);
    }

    [Fact]
    public void No_reader_is_ever_handed_a_meeting_recorded_with_no_length()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var audioFile = CorpusFiles.Locate(
            corpus.Root, CorpusFiles.PathFor(prepared.MeetingId, MeetingAudio.FileName));

        var handed = new List<(bool Audio, Duration? Length)>();
        var lengthWentDownOverTheFile = new List<bool>();

        context.SavingChanges += (_, _) =>
        {
            handed.Add(WhatAnOutsideReaderSees());

            if (context.ChangeTracker.Entries<Meeting>().Any(entry =>
                    entry.State is EntityState.Modified
                    && entry.Property(row => row.Duration).IsModified))
            {
                audioFile.Refresh();
                lengthWentDownOverTheFile.Add(audioFile.Exists);
            }
        };

        context.SavedChanges += (_, _) => handed.Add(WhatAnOutsideReaderSees());

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        handed.Add(WhatAnOutsideReaderSees());

        handed.ShouldContain(seen => !seen.Audio && !seen.Length.HasValue);
        handed.ShouldContain(seen => seen.Audio && seen.Length.HasValue);

        foreach (var (audio, length) in handed)
        {
            audio.ShouldBe(length is not null);
        }

        lengthWentDownOverTheFile.ShouldHaveSingleItem().ShouldBeFalse();

        (bool Audio, Duration? Length) WhatAnOutsideReaderSees()
        {
            using var reading = CorpusDatabase.OpenReadOnly(corpus.Root);

            var seen = reading.Meetings
                .Where(row => row.Id == prepared.MeetingId)
                .Select(row => new
                {
                    Audio = reading.Artifacts.Any(artifact =>
                        artifact.MeetingId == row.Id && artifact.Kind == ArtifactKind.Audio),
                    row.Duration,
                })
                .Single();

            return (seen.Audio, seen.Duration);
        }
    }

    [Fact]
    public void A_meeting_nobody_named_comes_out_of_recording_with_no_name()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);
        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Title.ShouldBeNull();
    }

    [Fact]
    public void Stopping_a_recording_queues_no_work_on_the_meeting()
    {
        using var context = corpus.OpenMigrated();
        new CorpusSettings(context).WhenARecordingEnds(PostRecordingAction.DoNothing, now);

        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var finished = MeetingRecordings.Finish(context, prepared.MeetingId, now);

        finished.Queued.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.ShouldBeEmpty();
    }

    [Fact]
    public void Stopping_a_recording_somebody_asked_to_transcribe_queues_exactly_that()
    {
        using var context = corpus.OpenMigrated();
        new CorpusSettings(context).WhenARecordingEnds(PostRecordingAction.Transcribe, now);

        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var stopped = now + Duration.FromSeconds(2);
        var finished = MeetingRecordings.Finish(context, prepared.MeetingId, stopped);

        finished.Queued.ShouldBe([JobKind.Transcribe]);

        using var reopened = corpus.Open();
        var queued = reopened.ProcessingJobs.Single();

        queued.MeetingId.ShouldBe(prepared.MeetingId);
        queued.Kind.ShouldBe(JobKind.Transcribe);
        queued.State.ShouldBe(JobState.Pending);
        queued.StartedAt.ShouldBeNull();
        queued.CreatedAt.ShouldBe(stopped);
    }

    [Fact]
    public void Stopping_a_recording_somebody_asked_to_summarise_queues_only_the_transcription()
    {
        using var context = corpus.OpenMigrated();
        new CorpusSettings(context).WhenARecordingEnds(PostRecordingAction.TranscribeAndSummarise, now);

        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        MeetingRecordings.Finish(context, prepared.MeetingId, now);

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Select(job => job.Kind).ShouldBe([JobKind.Transcribe]);
    }

    [Fact]
    public void A_finish_run_again_over_a_meeting_already_queued_queues_nothing_and_still_finishes()
    {
        using var context = corpus.OpenMigrated();
        new CorpusSettings(context).WhenARecordingEnds(PostRecordingAction.Transcribe, now);

        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        MeetingRecordings.Finish(context, prepared.MeetingId, now);
        var again = MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(5));

        again.MeetingId.ShouldBe(prepared.MeetingId);

        again.Queued.ShouldBeEmpty();

        using var reopened = corpus.Open();
        reopened.ProcessingJobs.Count().ShouldBe(1);
    }

    [Fact]
    public void The_meeting_is_recognisable_with_the_database_deleted()
    {
        Guid recorded;
        using (var context = corpus.OpenMigrated())
        {
            using var prepared = MeetingRecordings.Open(context, "es", now);
            recorded = prepared.MeetingId;
            Fabricated.Spools(prepared.Spool, seconds: 2);
            MeetingRecordings.Finish(context, prepared.MeetingId, now);
        }

        CorpusDatabaseGone();

        var card = MeetingManifest.Read(
            CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(recorded, "manifest.json")));

        card.MeetingId.ShouldBe(recorded);
        card.StartedAt.ShouldBe(now);
        card.Profile.ShouldBe(CapturedAudio.Profile);
        card.Language.ShouldBe("es");
    }

    [Fact]
    public void A_recording_of_no_meeting_this_corpus_knows_is_refused()
    {
        using var context = corpus.OpenMigrated();

        Should.Throw<RecordingException>(
            () => MeetingRecordings.Finish(context, Guid.NewGuid(), now));
    }

    [Fact]
    public void A_folder_holding_another_meetings_recording_is_refused()
    {
        using var context = corpus.OpenMigrated();
        using var mine = MeetingRecordings.Open(context, "es", now);
        using var yours = MeetingRecordings.Open(context, "es", now);

        Fabricated.Spools(mine.Spool, seconds: 2);
        SpoolManifest.Write(mine.Spool, Fabricated.CardFor(yours.MeetingId, now));

        var refused = Should.Throw<RecordingException>(
            () => MeetingRecordings.Finish(context, mine.MeetingId, now));

        refused.Message.ShouldContain(yours.MeetingId.ToString());

        using var reopened = corpus.Open();
        reopened.Artifacts.ShouldBeEmpty();
    }

    [Fact]
    public void What_channel_0_stopped_following_and_when_is_in_the_corpus_with_the_folder_gone()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 3);

        var card = new SpoolCard(
            prepared.MeetingId,
            Guid.NewGuid(),
            now,
            CapturedAudio.Profile,
            CaptureMode.OneProgram,
            [
                new SpooledSource(AudioChannel.Loopback, "teams (pid 8124)", null),
                new SpooledSource(AudioChannel.Microphone, "Headset", "{0.0.1.00000000}.{mic}"),
            ]);

        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var moved = now + Duration.FromSeconds(1);
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            moved,
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(3));

        prepared.Dispose();
        prepared.Spool.Delete(recursive: true);

        using var reopened = corpus.Open();
        var change = reopened.CaptureSourceChanges.Single();

        change.MeetingId.ShouldBe(prepared.MeetingId);
        change.At.ShouldBe(moved);
        change.Channel.ShouldBe(AudioChannel.Loopback);
        change.WasHearing.ShouldBe("teams (pid 8124)");
        change.Heard.ShouldBe("everything this machine plays");
        change.DeviceId.ShouldBeNull();
        change.Mode.ShouldBe(CaptureMode.WholeMachine);

        var run = reopened.CaptureRuns.Single();
        run.OthersCaptureMode.ShouldBe(CaptureMode.OneProgram);
        run.OthersProcess.ShouldBe("teams (pid 8124)");
    }

    [Fact]
    public void A_channel_zero_moved_onto_another_program_is_stored_as_one_program()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 3);

        var card = new SpoolCard(
            prepared.MeetingId,
            Guid.NewGuid(),
            now,
            CapturedAudio.Profile,
            CaptureMode.OneProgram,
            [
                new SpooledSource(AudioChannel.Loopback, "teams (pid 8124)", null),
                new SpooledSource(AudioChannel.Microphone, "Headset", "{0.0.1.00000000}.{mic}"),
            ]);

        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            now + Duration.FromSeconds(1),
            AudioChannel.Loopback,
            "teams (pid 9902)",
            "teams (pid 8124)",
            Mode: CaptureMode.OneProgram));

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(3));

        using var reopened = corpus.Open();
        var change = reopened.CaptureSourceChanges.Single();

        change.Heard.ShouldBe("teams (pid 9902)");
        change.Mode.ShouldBe(CaptureMode.OneProgram);
    }

    [Fact]
    public void A_recording_that_changed_nothing_leaves_nothing_saying_it_did()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        SpoolChanges.In(prepared.Spool).Exists.ShouldBeFalse();

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        using var reopened = corpus.Open();
        reopened.CaptureSourceChanges.ShouldBeEmpty();
    }

    [Fact]
    public void Finishing_the_same_recording_twice_leaves_one_row_per_move()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var moved = now + Duration.FromSeconds(1);
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            moved, AudioChannel.Loopback, "everything this machine plays", "teams (pid 8124)", Mode: CaptureMode.WholeMachine));

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));
        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        using var reopened = corpus.Open();
        var change = reopened.CaptureSourceChanges.Single();

        change.At.ShouldBe(moved);
        change.Channel.ShouldBe(AudioChannel.Loopback);
    }

    [Fact]
    public void One_channel_that_moved_twice_at_one_instant_is_what_it_ended_on()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var moved = now + Duration.FromSeconds(1);
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            moved, AudioChannel.Microphone, "Laptop microphone", "Headset", "{0.0.1.0}.{laptop}"));
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            moved, AudioChannel.Microphone, "Desk microphone", "Laptop microphone", "{0.0.1.0}.{desk}"));

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        using var reopened = corpus.Open();
        var change = reopened.CaptureSourceChanges.Single();

        change.Heard.ShouldBe("Desk microphone");
        change.DeviceId.ShouldBe("{0.0.1.0}.{desk}");
    }

    [Fact]
    public void Two_microphones_sharing_a_name_are_told_apart_in_the_folder_and_in_the_corpus()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var moved = now + Duration.FromSeconds(1);
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            moved, AudioChannel.Microphone, "Headset", "Headset", "{0.0.1.00000000}.{other-headset}"));

        var onDisk = SpoolManifest.Find(prepared.Spool)!.On(AudioChannel.Microphone);
        onDisk.Heard.ShouldBe("Headset");
        onDisk.DeviceId.ShouldBe("{0.0.1.00000000}.{mic}");

        var changed = SpoolChanges.Find(prepared.Spool).ShouldHaveSingleItem();
        changed.At.ShouldBe(moved);
        changed.Heard.ShouldBe("Headset");
        changed.DeviceId.ShouldBe("{0.0.1.00000000}.{other-headset}");

        onDisk.DeviceId.ShouldNotBe(changed.DeviceId);

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2));

        using var reopened = corpus.Open();
        reopened.CaptureRuns.Single(row => row.MeetingId == prepared.MeetingId).MeDeviceId
            .ShouldBe("{0.0.1.00000000}.{mic}");

        var change = reopened.CaptureSourceChanges.Single();
        change.Heard.ShouldBe("Headset");
        change.WasHearing.ShouldBe("Headset");
        change.DeviceId.ShouldBe("{0.0.1.00000000}.{other-headset}");
    }

    [Fact]
    public void Both_channels_moving_are_two_facts_with_their_own_instants()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 3);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var loopbackMoved = now + Duration.FromSeconds(1);
        var microphoneMoved = now + Duration.FromSeconds(2);

        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            loopbackMoved,
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));
        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            microphoneMoved,
            AudioChannel.Microphone,
            "Laptop microphone",
            "Headset",
            "{0.0.1.00000000}.{laptop}"));

        MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(3));

        using var reopened = corpus.Open();
        var changes = reopened.CaptureSourceChanges.OrderBy(row => row.At).ToList();

        changes.Count.ShouldBe(2);

        changes[0].At.ShouldBe(loopbackMoved);
        changes[0].Channel.ShouldBe(AudioChannel.Loopback);
        changes[0].DeviceId.ShouldBeNull();

        changes[1].At.ShouldBe(microphoneMoved);
        changes[1].Channel.ShouldBe(AudioChannel.Microphone);
        changes[1].Heard.ShouldBe("Laptop microphone");
        changes[1].WasHearing.ShouldBe("Headset");
        changes[1].DeviceId.ShouldBe("{0.0.1.00000000}.{laptop}");
    }

    [Fact]
    public void A_changes_file_that_cannot_be_read_stops_the_finish_before_anything_is_written()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        SpoolChanges.Append(prepared.Spool, new SourceChanged(
            now + Duration.FromSeconds(1),
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));

        File.AppendAllText(
            SpoolChanges.In(prepared.Spool).FullName, "{\"at\": " + Environment.NewLine);

        var refused = Should.Throw<AudioCaptureException>(
            () => MeetingRecordings.Finish(
                context, prepared.MeetingId, now + Duration.FromSeconds(2)));

        refused.Message.ShouldContain(SpoolChanges.FileName);

        using var reopened = corpus.Open();
        reopened.Artifacts.Any(row => row.Kind == ArtifactKind.Audio).ShouldBeFalse();
        reopened.Meetings.Single().Duration.ShouldBeNull();
        reopened.CaptureSourceChanges.ShouldBeEmpty();

        CorpusFiles.Locate(
            corpus.Root, CorpusFiles.PathFor(prepared.MeetingId, MeetingAudio.FileName))
            .Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_finish_cut_off_between_the_rename_and_the_commit_completes_on_the_next_attempt()
    {
        Guid recorded;
        string path;
        string hash;
        using (var context = corpus.OpenMigrated())
        {
            using var prepared = MeetingRecordings.Open(context, "es", now);
            recorded = prepared.MeetingId;
            Fabricated.Spools(prepared.Spool, seconds: 2);

            var card = Fabricated.CardFor(prepared.MeetingId, now);
            SpoolManifest.Write(prepared.Spool, card);
            MeetingRecordings.Began(context, card);

            path = CorpusFiles.PathFor(prepared.MeetingId, MeetingAudio.FileName);
            hash = Fabricated.FileAudioDirectly(context, prepared.MeetingId, prepared.Spool, now);

            context.Artifacts.RemoveRange(context.Artifacts.Where(row => row.Kind == ArtifactKind.Audio));
            context.SaveChanges();
        }

        using var reopened = corpus.Open();
        var again = MeetingRecordings.Finish(reopened, recorded, now + Duration.FromSeconds(5));

        again.Audio.Sha256.ShouldBe(hash);
        again.Length.Milliseconds.ShouldBeInRange(1_950, 2_050);

        using var checked_ = corpus.Open();
        checked_.Meetings.Single().Duration.ShouldBe(again.Length);
        checked_.Artifacts.Count(row => row.Kind == ArtifactKind.Audio).ShouldBe(1);

        var written = CorpusFiles.Locate(corpus.Root, path);
        CorpusFiles.Sha256Of(written).ShouldBe(hash);
    }

    [Fact]
    public void A_file_standing_where_the_audio_goes_that_is_not_this_recording_is_refused()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        var path = CorpusFiles.PathFor(prepared.MeetingId, MeetingAudio.FileName);
        var destination = CorpusFiles.Locate(corpus.Root, path);
        destination.Directory!.Create();
        File.WriteAllBytes(destination.FullName, [9, 9, 9, 9]);

        Should.Throw<RecordingException>(
            () => MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(2)));

        using var reopened = corpus.Open();
        reopened.Artifacts.Any(row => row.Kind == ArtifactKind.Audio).ShouldBeFalse();
        reopened.Meetings.Single().Duration.ShouldBeNull();
        File.ReadAllBytes(destination.FullName).ShouldBe(new byte[] { 9, 9, 9, 9 });
    }

    [Fact]
    public void Nothing_this_finish_hashes_is_hashed_under_the_corpus_write_lock()
    {
        var code = SourceText.WithoutProse(
            RepositoryTree.At("src/MeetingTranscriber.Recording/MeetingRecordings.cs"));

        var begin = code.IndexOf("BeginTransaction(", StringComparison.Ordinal);
        var commit = code.IndexOf("filing.Commit()", StringComparison.Ordinal);

        begin.ShouldBeGreaterThanOrEqualTo(0);
        commit.ShouldBeGreaterThan(begin);

        code[begin..commit].ShouldNotContain(
            "Sha256Of(",
            customMessage:
            "MeetingRecordings.cs hashes something between the one BeginTransaction( and the one "
            + "filing.Commit() — everything this finish hashes has to be read outside the corpus's "
            + "write lock, because an hour of two-channel audio is over a gigabyte and hashing it "
            + "under the lock would refuse every other writer for as long as the disk took.");
    }

    [Fact]
    public void The_length_and_the_audio_row_of_an_adopted_file_are_one_save()
    {
        using var context = corpus.OpenMigrated();
        using var prepared = MeetingRecordings.Open(context, "es", now);
        Fabricated.Spools(prepared.Spool, seconds: 2);

        var card = Fabricated.CardFor(prepared.MeetingId, now);
        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        Fabricated.FileAudioDirectly(context, prepared.MeetingId, prepared.Spool, now);

        context.Artifacts.RemoveRange(context.Artifacts.Where(row => row.Kind == ArtifactKind.Audio));
        context.SaveChanges();

        var manifest = CorpusFiles.Locate(
            corpus.Root, CorpusFiles.PathFor(prepared.MeetingId, MeetingManifest.FileName));
        manifest.Directory!.Create();
        File.WriteAllText(manifest.FullName, "{}");

        using var held = manifest.Open(new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.None,
        });

        var refused = Should.Throw<Exception>(
            () => MeetingRecordings.Finish(context, prepared.MeetingId, now + Duration.FromSeconds(5)));

        (refused is IOException or UnauthorizedAccessException).ShouldBeTrue(
            $"the manifest write should refuse over a held file; it threw {refused.GetType()}");

        held.Dispose();

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();
        meeting.Duration.ShouldNotBeNull();
        reopened.Artifacts.Count(row => row.Kind == ArtifactKind.Audio).ShouldBe(1);
    }

    [Fact]
    public void A_stop_that_could_not_write_its_job_row_leaves_no_meeting_recorded_and_un_queued()
    {
        Guid recorded;
        DirectoryInfo spool;
        using (var context = corpus.OpenMigrated())
        {
            new CorpusSettings(context).WhenARecordingEnds(PostRecordingAction.Transcribe, now);

            using var prepared = MeetingRecordings.Open(context, "es", now);
            recorded = prepared.MeetingId;
            spool = prepared.Spool;
            Fabricated.Spools(prepared.Spool, seconds: 2);

            var card = Fabricated.CardFor(prepared.MeetingId, now);
            SpoolManifest.Write(prepared.Spool, card);
            MeetingRecordings.Began(context, card);

            context.SavingChanges += (_, _) =>
            {
                if (context.ChangeTracker.Entries<ProcessingJob>().Any(entry => entry.State == EntityState.Added))
                {
                    throw new InvalidOperationException("the job row could not be written");
                }
            };

            Should.Throw<InvalidOperationException>(
                () => MeetingRecordings.Finish(context, recorded, now + Duration.FromSeconds(2)));

            spool.Refresh();
            spool.Exists.ShouldBeTrue();
            BlockSpool.FileFor(spool, AudioChannel.Loopback).Exists.ShouldBeTrue();
            BlockSpool.FileFor(spool, AudioChannel.Microphone).Exists.ShouldBeTrue();
            SpoolManifest.In(spool).Exists.ShouldBeTrue();
        }

        using (var reopened = corpus.Open())
        {
            reopened.Meetings.Single().Duration.ShouldBeNull();
            reopened.Artifacts.Any(row => row.Kind == ArtifactKind.Audio).ShouldBeFalse();
            reopened.ProcessingJobs.ShouldBeEmpty();
        }

        using var retry = corpus.Open();
        var again = MeetingRecordings.Finish(retry, recorded, now + Duration.FromSeconds(5));

        again.Queued.ShouldBe([JobKind.Transcribe]);

        using var final = corpus.Open();
        final.ProcessingJobs.Single().Kind.ShouldBe(JobKind.Transcribe);
    }

    [Fact]
    public void A_stopped_recording_leaves_nothing_in_the_spool()
    {
        using var context = corpus.OpenMigrated();
        Guid meetingId;
        var spool = Recorded(context, out meetingId, seconds: 2);

        var finished = MeetingRecordings.Finish(context, meetingId, now + Duration.FromSeconds(2));

        finished.SpoolLeft.ShouldBeNull();
        spool.Refresh();
        spool.Exists.ShouldBeFalse();

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();
        meeting.Duration.ShouldBe(finished.Length);

        var audio = reopened.Artifacts.Single(row => row.Kind == ArtifactKind.Audio);
        var written = CorpusFiles.Locate(corpus.Root, audio.RelativePath);
        CorpusFiles.Sha256Of(written).ShouldBe(audio.Sha256);
    }

    [Fact]
    public void A_finish_whose_corpus_copy_is_gone_leaves_the_recording_where_it_is()
    {
        using var context = corpus.OpenMigrated();
        var spool = Recorded(context, out var meetingId, seconds: 2);
        var path = CorpusFiles.PathFor(meetingId, MeetingAudio.FileName);
        Fabricated.FileAudioDirectly(context, meetingId, spool, now);

        CorpusFiles.Locate(corpus.Root, path).Delete();

        var finished = MeetingRecordings.Finish(context, meetingId, now + Duration.FromSeconds(2));

        finished.SpoolLeft.ShouldNotBeNull();
        finished.SpoolLeft.ShouldContain("not on disk");

        spool.Refresh();
        spool.Exists.ShouldBeTrue();
        BlockSpool.FileFor(spool, AudioChannel.Loopback).Exists.ShouldBeTrue();
        BlockSpool.FileFor(spool, AudioChannel.Microphone).Exists.ShouldBeTrue();

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Duration.ShouldBe(finished.Length);
    }

    [Fact]
    public void A_folder_something_is_holding_is_left_and_said_so()
    {
        using var context = corpus.OpenMigrated();
        Guid meetingId;
        var spool = Recorded(context, out meetingId, seconds: 2);

        using var reading = ReadingMark.Take(spool);

        var finished = MeetingRecordings.Finish(context, meetingId, now + Duration.FromSeconds(2));

        finished.SpoolLeft.ShouldNotBeNull();
        finished.SpoolLeft.ShouldContain("reading");

        spool.Refresh();
        spool.Exists.ShouldBeTrue();

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Duration.ShouldBe(finished.Length);
        reopened.Artifacts.Count(row => row.Kind == ArtifactKind.Audio).ShouldBe(1);
    }

    [Fact]
    public void The_mark_is_let_go_however_the_finish_ends()
    {
        using var context = corpus.OpenMigrated();
        Guid meetingId;
        var spool = Recorded(context, out meetingId, seconds: 2);

        File.AppendAllText(
            SpoolChanges.In(spool).FullName, "{\"at\": " + Environment.NewLine);

        Should.Throw<AudioCaptureException>(
            () => MeetingRecordings.Finish(context, meetingId, now + Duration.FromSeconds(2)));

        SavingMark.IsHeldIn(spool).ShouldBeFalse();

        using var reopened = corpus.Open();
        WaitingRecordings.In(reopened).Select(recording => recording.MeetingId).ShouldContain(meetingId);
    }

    private DirectoryInfo Recorded(CorpusDbContext context, out Guid meetingId, double seconds)
    {
        DirectoryInfo spool;
        Guid id;
        using (var prepared = MeetingRecordings.Open(context, "es", now))
        {
            id = prepared.MeetingId;
            spool = prepared.Spool;
            Fabricated.Spools(prepared.Spool, seconds);

            var card = Fabricated.CardFor(prepared.MeetingId, now);
            SpoolManifest.Write(prepared.Spool, card);
            MeetingRecordings.Began(context, card);
        }

        meetingId = id;
        return spool;
    }

    public void Dispose() => corpus.Dispose();

    private void CorpusDatabaseGone()
    {
        CorpusDatabase.ClearPoolsFor(corpus.Root);
        foreach (var file in corpus.Root.GetFiles("corpus.db*"))
        {
            file.Delete();
        }
    }
}
