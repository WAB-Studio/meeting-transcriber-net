using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Intake;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Tests.Intake;

public class MeetingIntakeTests
{
    private const string Fixture = DeepgramFixtures.TwoChannelShort;

    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero));

    private static readonly Duration AnHour = Duration.FromMilliseconds(3_600_000);

    private static readonly UtcTimestamp Later =
        UtcTimestamp.From(new DateTimeOffset(2026, 3, 5, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_response_becomes_a_meeting_with_its_source_and_its_derivatives()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var received = Receive(context, corpus.Root);

        var meeting = context.Meetings.Single();
        meeting.Id.ShouldBe(received.MeetingId);
        meeting.Title.ShouldBe("la del presupuesto");
        meeting.StartedAt.ShouldBe(When);
        meeting.Language.ShouldBe("es");
        meeting.SourceProfile.ShouldBe(DeepgramFixtures.ProfileOf(Fixture));

        meeting.Duration!.Value.Milliseconds.ShouldBeGreaterThan(0);

        received.WasAlreadyThere.ShouldBeFalse();
        received.Response.Kind.ShouldBe(ArtifactKind.DeepgramResponse);
        received.Response.Origin.ShouldBe(ArtifactOrigin.Source);
        received.Response.Sha256.ShouldBe(CorpusFiles.Sha256Of(new FileInfo(DeepgramFixtures.PathOf(Fixture))));
        received.Turns.ShouldBe(context.Utterances.Count(turn => turn.MeetingId == received.MeetingId));

        CorpusFiles.Locate(corpus.Root, received.Response.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, received.Transcript.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, received.Utterances.RelativePath).Exists.ShouldBeTrue();

        context.AuditEvents.Single().MeetingId.ShouldBe(received.MeetingId);
    }

    [Fact]
    public void The_same_response_under_another_name_is_the_same_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var first = Receive(context, corpus.Root);

        var elsewhere = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():n}.json");
        File.Copy(DeepgramFixtures.PathOf(Fixture), elsewhere);
        try
        {
            var second = Receive(context, corpus.Root, new FileInfo(elsewhere));

            second.MeetingId.ShouldBe(first.MeetingId);
            second.WasAlreadyThere.ShouldBeTrue();
            second.Turns.ShouldBe(first.Turns);
            second.Response.Id.ShouldBe(first.Response.Id);
            context.Meetings.Count().ShouldBe(1);
            context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.DeepgramResponse).ShouldBe(1);
        }
        finally
        {
            File.Delete(elsewhere);
        }
    }

    [Fact]
    public void A_meeting_whose_derivatives_are_gone_gets_them_back_from_the_response_it_has()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var first = Receive(context, corpus.Root);

        foreach (var derived in context.Artifacts.Where(artifact => artifact.Origin == ArtifactOrigin.Derived).ToArray())
        {
            CorpusFiles.Locate(corpus.Root, derived.RelativePath).Delete();
            context.Artifacts.Remove(derived);
        }

        context.Utterances.Where(turn => turn.MeetingId == first.MeetingId).ExecuteDelete();
        context.SaveChanges();

        var again = Receive(context, corpus.Root);

        again.MeetingId.ShouldBe(first.MeetingId);
        again.Turns.ShouldBe(first.Turns);
        context.Meetings.Count().ShouldBe(1);
        CorpusFiles.Locate(corpus.Root, again.Transcript.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, again.Utterances.RelativePath).Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_meeting_whose_response_is_gone_gets_it_back_when_the_same_bytes_are_filed_again()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var first = Receive(context, corpus.Root);
        var response = CorpusFiles.Locate(corpus.Root, first.Response.RelativePath);

        response.Delete();

        var again = Receive(context, corpus.Root);

        again.MeetingId.ShouldBe(first.MeetingId);
        again.WasAlreadyThere.ShouldBeTrue();
        again.Turns.ShouldBe(first.Turns);
        context.Meetings.Count().ShouldBe(1);
        context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.DeepgramResponse).ShouldBe(1);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void A_response_that_disagrees_with_its_profile_is_refused_with_nothing_filed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<AudioContractException>(
            () => Receive(context, corpus.Root, profile: SourceProfile.Diarize));

        context.Meetings.ShouldBeEmpty();
        context.Artifacts.ShouldBeEmpty();
        Directory.Exists(Path.Combine(corpus.Root.FullName, CorpusFiles.Meetings)).ShouldBeFalse();
    }

    [Fact]
    public void A_response_that_is_not_there_says_which_file()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var missing = new FileInfo(Path.Combine(corpus.Root.FullName, "nothing.json"));

        var refused = Should.Throw<IntakeException>(() => Receive(context, corpus.Root, missing));

        refused.Message.ShouldContain(missing.FullName);
    }

    [Fact]
    public void A_filed_response_already_names_whoever_said_they_are_using_this()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var ada = new TestCorpusEditor(context, When).SetMe("Ada");

        var received = Receive(
            context,
            corpus.Root,
            new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe)),
            DeepgramFixtures.ProfileOf(DeepgramFixtures.TwoChannelOneVoiceMe));

        context.SpeakerAssignments.Single().PersonId.ShouldBe(ada.Id);

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, received.Transcript.RelativePath).FullName)
            .ShouldContain("## Ada — ");
    }

    [Fact]
    public void An_imported_meeting_is_active()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;

        using (var context = corpus.OpenMigrated())
        {
            meetingId = Receive(context, corpus.Root).MeetingId;
        }

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single(row => row.Id == meetingId);

        meeting.LifecycleState.ShouldBe(LifecycleState.Active);
        meeting.DeletedAt.ShouldBeNull();
    }

    [Fact]
    public void A_response_for_a_meeting_this_corpus_recorded_leaves_one_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        var received = ReceiveInto(context, meetingId);

        context.Meetings.Count().ShouldBe(1);
        received.MeetingId.ShouldBe(meetingId);
        received.WasAlreadyThere.ShouldBeFalse();

        context.Artifacts.Where(row => row.MeetingId == meetingId)
            .Select(row => row.Kind)
            .ToList()
            .ShouldBe(
                [
                    ArtifactKind.Audio,
                    ArtifactKind.DeepgramResponse,
                    ArtifactKind.Manifest,
                    ArtifactKind.Transcript,
                    ArtifactKind.Utterances,
                ],
                ignoreOrder: true);

        var turns = context.Utterances.Count(turn => turn.MeetingId == meetingId);
        turns.ShouldBeGreaterThan(0);
        received.Turns.ShouldBe(turns);

        CorpusFiles.Locate(corpus.Root, received.Response.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, received.Transcript.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, received.Utterances.RelativePath).Exists.ShouldBeTrue();

        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void A_recorded_meeting_a_response_arrives_for_is_a_third_thing_in_the_audit()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        ReceiveInto(context, meetingId);

        context.AuditEvents.Single(row => row.MeetingId == meetingId).Action.ShouldBe("response filed");
    }

    [Fact]
    public void A_response_whose_speech_outruns_the_meetings_audio_is_filed_and_says_so()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var tenMinutes = Duration.FromMilliseconds(600_000);
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When, tenMinutes);

        var received = ReceiveInto(context, meetingId, DeepgramFixtures.TwoChannelLong);

        received.Turns.ShouldBeGreaterThan(0);
        var lastEnd = context.Utterances.Where(turn => turn.MeetingId == meetingId).Max(turn => turn.End);
        received.PastTheAudio.ShouldNotBeNull();
        received.PastTheAudio.SpeechEnds.ShouldBe(lastEnd);
        received.PastTheAudio.Audio.ShouldBe(tenMinutes);
    }

    [Fact]
    public void A_response_inside_the_meetings_audio_says_nothing_of_it()
    {
        Duration lastEnd;
        using (var measuring = new TemporaryCorpus())
        using (var measured = measuring.OpenMigrated())
        {
            var first = RecordedMeetings.Recorded(measured, SourceProfile.Multichannel, When, AnHour);
            ReceiveInto(measured, first);
            lastEnd = measured.Utterances.Where(turn => turn.MeetingId == first).Max(turn => turn.End);
        }

        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(
            context, SourceProfile.Multichannel, When, Duration.FromMilliseconds(lastEnd.Milliseconds - 500));

        ReceiveInto(context, meetingId).PastTheAudio.ShouldBeNull();
    }

    [Fact]
    public void A_response_filed_onto_a_recorded_meeting_never_changes_its_length()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;

        using (var context = corpus.OpenMigrated())
        {
            meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When, AnHour);
            ReceiveInto(context, meetingId);
        }

        using var reopened = corpus.Open();
        reopened.Meetings.Single(row => row.Id == meetingId).Duration!.Value.ShouldBe(AnHour);
    }

    [Theory]
    [InlineData(SourceProfile.Multichannel, DeepgramFixtures.SingleTrackDiarized)]
    [InlineData(SourceProfile.Diarize, DeepgramFixtures.TwoChannelShort)]
    public void A_response_is_read_under_the_profile_the_meeting_was_recorded_as(
        SourceProfile recordedAs, string response)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, recordedAs, When);

        Should.Throw<AudioContractException>(() => ReceiveInto(context, meetingId, response));

        context.Artifacts.Count(row => row.MeetingId == meetingId).ShouldBe(1);
        context.AuditEvents.ShouldBeEmpty();

        var folder = new DirectoryInfo(
            Path.Combine(corpus.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));
        folder.EnumerateFiles(ResponseVersions.First).ShouldBeEmpty();
        folder.EnumerateFiles($"*{CorpusFiles.UnfinishedSuffix}").ShouldBeEmpty();
    }

    [Fact]
    public void A_response_already_filed_onto_another_meeting_is_refused()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var itsOwn = Receive(context, corpus.Root);
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        var refused = Should.Throw<IntakeException>(() => ReceiveInto(context, meetingId));

        refused.Message.ShouldContain(itsOwn.MeetingId.ToString());
        refused.Message.ShouldContain(meetingId.ToString());
        context.Meetings.Count().ShouldBe(2);
        context.Artifacts.Count(row => row.MeetingId == meetingId).ShouldBe(1);
    }

    [Fact]
    public void A_second_response_is_never_written_over_the_first()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;

        using (var context = corpus.OpenMigrated())
        {
            meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            ReceiveInto(context, meetingId);

            var refused = Should.Throw<IntakeException>(() => MeetingIntake.ReceiveInto(
                context,
                meetingId,
                new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe)),
                Later));

            refused.Message.ShouldContain(meetingId.ToString());
            refused.Message.ShouldContain("never written over");
        }

        using var reopened = corpus.Open();
        var filed = reopened.Artifacts.Single(row =>
            row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse);

        var first = CorpusFiles.Sha256Of(new FileInfo(DeepgramFixtures.PathOf(Fixture)));
        filed.Sha256.ShouldBe(first);
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, filed.RelativePath)).ShouldBe(first);

        reopened.AuditEvents.Single(row => row.MeetingId == meetingId).Action.ShouldBe("response filed");
        reopened.Meetings.Single(row => row.Id == meetingId).UpdatedAt.ShouldBe(When);
    }

    [Fact]
    public void A_second_response_is_refused_even_when_the_first_is_missing_from_the_disk()
    {
        using var corpus = new TemporaryCorpus();
        Guid meetingId;
        string sha256;

        using (var context = corpus.OpenMigrated())
        {
            meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);
            var first = ReceiveInto(context, meetingId);
            sha256 = first.Response.Sha256;

            CorpusFiles.Locate(corpus.Root, first.Response.RelativePath).Delete();

            var refused = Should.Throw<IntakeException>(() => MeetingIntake.ReceiveInto(
                context,
                meetingId,
                new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe)),
                Later));

            refused.Message.ShouldContain(meetingId.ToString());
            refused.Message.ShouldContain(sha256);
        }

        using var reopened = corpus.Open();
        var filed = reopened.Artifacts.Single(row =>
            row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse);

        filed.Sha256.ShouldBe(sha256);
        reopened.AuditEvents.Count(row => row.MeetingId == meetingId).ShouldBe(1);
        reopened.Meetings.Single(row => row.Id == meetingId).UpdatedAt.ShouldBe(When);
    }

    [Fact]
    public void The_same_response_filed_onto_a_meeting_twice_is_one_filing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        var first = ReceiveInto(context, meetingId);
        var confirmed = first.Response.ConfirmedAt;

        var second = ReceiveInto(context, meetingId);

        second.WasAlreadyThere.ShouldBeTrue();
        second.MeetingId.ShouldBe(meetingId);
        second.Turns.ShouldBe(first.Turns);
        second.Response.Id.ShouldBe(first.Response.Id);
        second.Response.ConfirmedAt.ShouldBe(confirmed);
        context.Artifacts.Count(row =>
            row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse).ShouldBe(1);

        CorpusFiles.Locate(corpus.Root, first.Response.RelativePath).Delete();

        var third = ReceiveInto(context, meetingId);

        third.PutBack.ShouldContain(first.Response.RelativePath);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void Another_version_is_filed_beside_the_first_and_the_first_is_untouched()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        var first = ReceiveInto(context, meetingId, DeepgramFixtures.TwoChannelShort);
        var firstBytesOnDisk = CorpusFiles.Sha256Of(
            CorpusFiles.Locate(corpus.Root, first.Response.RelativePath));

        var second = ReceiveAgainInto(context, meetingId, DeepgramFixtures.TwoChannelOneVoiceMe, Later);

        context.Artifacts
            .Count(row => row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse)
            .ShouldBe(2);

        var refreshedFirst = context.Artifacts.Single(row => row.Id == first.Response.Id);
        refreshedFirst.Sha256.ShouldBe(first.Response.Sha256);
        refreshedFirst.RelativePath.ShouldBe(CorpusFiles.PathFor(meetingId, ResponseVersions.First));
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, refreshedFirst.RelativePath))
            .ShouldBe(firstBytesOnDisk);

        second.Response.RelativePath.ShouldBe(CorpusFiles.PathFor(meetingId, ResponseVersions.Named(2)));

        context.AuditEvents
            .Count(row => row.MeetingId == meetingId && row.Action == "response filed again")
            .ShouldBe(1);
    }

    [Fact]
    public void The_same_bytes_filed_as_another_version_are_one_filing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        ReceiveInto(context, meetingId, DeepgramFixtures.TwoChannelShort);

        var again = ReceiveAgainInto(context, meetingId, DeepgramFixtures.TwoChannelShort, Later);

        again.WasAlreadyThere.ShouldBeTrue();
        context.Artifacts
            .Count(row => row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse)
            .ShouldBe(1);

        var folder = new DirectoryInfo(
            Path.Combine(corpus.Root.FullName, CorpusFiles.Meetings, meetingId.ToString()));
        folder.EnumerateFiles("deepgram*.json").Count().ShouldBe(1);
    }

    [Fact]
    public void A_third_response_is_the_third_version()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        ReceiveInto(context, meetingId, DeepgramFixtures.TwoChannelShort);
        ReceiveAgainInto(context, meetingId, DeepgramFixtures.TwoChannelOneVoiceMe, Later);
        ReceiveAgainInto(context, meetingId, DeepgramFixtures.TwoChannelSilentMe, Later);

        var paths = context.Artifacts
            .Where(row => row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse)
            .Select(row => row.RelativePath)
            .ToArray();

        paths.ShouldBe(
            [
                CorpusFiles.PathFor(meetingId, ResponseVersions.First),
                CorpusFiles.PathFor(meetingId, ResponseVersions.Named(2)),
                CorpusFiles.PathFor(meetingId, ResponseVersions.Named(3)),
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void A_response_name_outside_the_series_is_refused_before_anything_is_filed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = RecordedMeetings.Recorded(context, SourceProfile.Multichannel, When);

        ReceiveInto(context, meetingId, DeepgramFixtures.TwoChannelShort);

        DurableArtifact.Write(
            context,
            meetingId,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meetingId, "somebody-elses.json"),
            Later,
            stream => stream.Write("{}"u8));

        var refused = Should.Throw<IntakeException>(() => ReceiveAgainInto(
            context, meetingId, DeepgramFixtures.TwoChannelOneVoiceMe, Later));

        refused.Message.ShouldContain("somebody-elses.json");
        context.Artifacts
            .Count(row => row.MeetingId == meetingId && row.Kind == ArtifactKind.DeepgramResponse)
            .ShouldBe(2);
    }

    [Fact]
    public void A_meeting_with_no_audio_is_not_something_a_response_is_of()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetingId = Guid.NewGuid();

        context.Meetings.Add(new Meeting
        {
            Id = meetingId,
            StartedAt = When,
            SourceProfile = SourceProfile.Multichannel,
            Language = "es",
            CreatedAt = When,
            UpdatedAt = When,
        });
        context.SaveChanges();

        var refused = Should.Throw<IntakeException>(() => ReceiveInto(context, meetingId));

        refused.Message.ShouldContain(meetingId.ToString());
        refused.Message.ShouldContain("recovery");
        context.Artifacts.ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_this_corpus_does_not_hold_is_refused_by_name()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var nothing = Guid.NewGuid();

        var refused = Should.Throw<IntakeException>(() => ReceiveInto(context, nothing));

        refused.Message.ShouldContain(nothing.ToString());
        context.Meetings.ShouldBeEmpty();
    }

    private static ReceivedMeeting Receive(
        CorpusDbContext context,
        DirectoryInfo root,
        FileInfo? response = null,
        SourceProfile? profile = null) => MeetingIntake.Receive(
            context,
            response ?? new FileInfo(DeepgramFixtures.PathOf(Fixture)),
            new MeetingDetails(
                When,
                profile ?? DeepgramFixtures.ProfileOf(Fixture),
                "es",
                "la del presupuesto"),
            When);

    private static ReceivedMeeting ReceiveInto(
        CorpusDbContext context, Guid meetingId, string response = Fixture) =>
        MeetingIntake.ReceiveInto(
            context, meetingId, new FileInfo(DeepgramFixtures.PathOf(response)), When);

    private static ReceivedMeeting ReceiveAgainInto(
        CorpusDbContext context, Guid meetingId, string response, UtcTimestamp now) =>
        MeetingIntake.ReceiveAgainInto(
            context, meetingId, new FileInfo(DeepgramFixtures.PathOf(response)), now);
}
