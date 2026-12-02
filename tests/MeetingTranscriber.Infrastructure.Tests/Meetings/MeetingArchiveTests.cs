using System.Diagnostics;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Meetings;

public sealed class MeetingArchiveTests : IDisposable
{
    private readonly TemporaryCorpus corpus = new();

    private static readonly UtcTimestamp Now = UtcTimestamp.Parse("2026-09-10T18:00:00.000Z");
    private static readonly UtcTimestamp Started = UtcTimestamp.Parse("2026-05-04T14:00:00.000Z");

    private static NewMeeting AMeeting(Guid id) => new(
        id,
        Started,
        Duration.FromMilliseconds(61_000),
        SourceProfile.Diarize,
        "es",
        "Kickoff con el cliente",
        "lo que quedó por decidir");

    private static SourceFile AResponse() => new(
        Kind: ArtifactKind.DeepgramResponse,
        FileName: ResponseVersions.First,
        Contents: into => into.Write("{}"u8),
        Verb: "imported",
        Detail: "the response at 'C:\\elsewhere\\paid.json'");

    private static SourceFile SomeAudio() => new(
        Kind: ArtifactKind.Audio,
        FileName: RecordingFiles.Audio,
        Contents: into => into.Write("RIFF"u8),
        Verb: "audio imported",
        Detail: "the audio at 'C:\\elsewhere\\meeting.wav'");

    [Fact]
    public void A_meeting_arriving_carries_what_the_door_said_and_nothing_it_did_not()
    {
        var meetingId = Guid.NewGuid();

        (Artifact Source, Artifact Card) filed;
        using (var context = corpus.OpenMigrated())
        {
            filed = MeetingArchive.New(context, AMeeting(meetingId), AResponse(), Now);
        }

        using var reopened = corpus.Open();
        var meeting = reopened.Meetings.Single();

        meeting.Id.ShouldBe(meetingId);
        meeting.Title.ShouldBe("Kickoff con el cliente");
        meeting.Context.ShouldBe("lo que quedó por decidir");
        meeting.StartedAt.ShouldBe(Started);
        meeting.Duration.ShouldBe(Duration.FromMilliseconds(61_000));
        meeting.SourceProfile.ShouldBe(SourceProfile.Diarize);
        meeting.Language.ShouldBe("es");
        meeting.CreatedAt.ShouldBe(Now);
        meeting.UpdatedAt.ShouldBe(Now);
        meeting.LifecycleState.ShouldBe(LifecycleState.Active);
        meeting.DeletedAt.ShouldBeNull();

        filed.Source.Kind.ShouldBe(ArtifactKind.DeepgramResponse);
        filed.Source.RelativePath.ShouldEndWith(AResponse().FileName);
        filed.Card.Kind.ShouldBe(ArtifactKind.Manifest);
        filed.Card.RelativePath.ShouldEndWith(MeetingManifest.FileName);

        var stored = reopened.Artifacts.Where(row => row.MeetingId == meetingId).ToList();
        stored.Select(row => row.Id).ShouldContain(filed.Source.Id);
        stored.Select(row => row.Id).ShouldContain(filed.Card.Id);
    }

    [Fact]
    public void The_recovery_card_is_written_after_the_source_is_committed()
    {
        var meetingId = Guid.NewGuid();

        var card = CorpusFiles.Locate(
            corpus.Root, CorpusFiles.PathFor(meetingId, MeetingManifest.FileName));
        card.Directory!.Create();
        File.WriteAllText(card.FullName, "{}");

        using (var context = corpus.OpenMigrated())
        {
            using var held = card.Open(new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.None,
            });

            var refused = Should.Throw<Exception>(
                () => MeetingArchive.New(context, AMeeting(meetingId), SomeAudio(), Now));

            (refused is IOException or UnauthorizedAccessException).ShouldBeTrue(
                $"the card write should refuse over a held file; it threw {refused.GetType()}");
        }

        using var reopened = corpus.Open();
        reopened.Meetings.Single().Id.ShouldBe(meetingId);

        var audio = reopened.Artifacts.Single(row =>
            row.MeetingId == meetingId && row.Kind == ArtifactKind.Audio);
        CorpusFiles.Locate(corpus.Root, audio.RelativePath).Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_file_arriving_onto_a_meeting_adds_no_second_meeting()
    {
        var meetingId = Guid.NewGuid();

        using (var context = corpus.OpenMigrated())
        {
            MeetingArchive.New(context, AMeeting(meetingId), AResponse(), Now);
            MeetingArchive.Onto(context, meetingId, SomeAudio(), Now);
        }

        using var reopened = corpus.Open();
        reopened.Meetings.Count().ShouldBe(1);

        reopened.AuditEvents
            .Where(row => row.MeetingId == meetingId)
            .OrderBy(row => row.Id)
            .Select(row => row.Action)
            .ToList()
            .ShouldBe(["imported", "audio imported"]);

        reopened.Artifacts
            .Where(row => row.MeetingId == meetingId)
            .Select(row => row.Kind)
            .ToList()
            .ShouldBe(
                [ArtifactKind.DeepgramResponse, ArtifactKind.Manifest, ArtifactKind.Audio],
                ignoreOrder: true);
    }

    [Fact]
    public void Each_door_keeps_its_own_word_in_the_audit()
    {
        var byResponse = Guid.NewGuid();
        var byAudio = Guid.NewGuid();

        using (var context = corpus.OpenMigrated())
        {
            MeetingArchive.New(context, AMeeting(byResponse), AResponse(), Now);
            MeetingArchive.New(context, AMeeting(byAudio), SomeAudio(), Now);
        }

        using var reopened = corpus.Open();

        var imported = reopened.AuditEvents.Single(row => row.MeetingId == byResponse);
        imported.Action.ShouldBe("imported");
        imported.Actor.ShouldBe(AuditActor.App);
        imported.Detail.ShouldBe("the response at 'C:\\elsewhere\\paid.json'");
        imported.OccurredAt.ShouldBe(Now);

        var brought = reopened.AuditEvents.Single(row => row.MeetingId == byAudio);
        brought.Action.ShouldBe("audio imported");
        brought.Actor.ShouldBe(AuditActor.App);
        brought.Detail.ShouldBe("the audio at 'C:\\elsewhere\\meeting.wav'");
    }

    [Fact]
    public void A_second_writer_is_not_kept_waiting_while_the_file_is_copied()
    {
        var meetingId = Guid.NewGuid();
        var elapsed = TimeSpan.Zero;

        var arriving = SomeAudio() with
        {
            Contents = into =>
            {
                var clock = Stopwatch.StartNew();
                using (var second = corpus.Open())
                {
                    new CorpusSettings(second).WhenARecordingEnds(PostRecordingAction.Transcribe, Now);
                }

                elapsed = clock.Elapsed;
                into.Write("RIFF"u8);
            },
        };

        using (var context = corpus.OpenMigrated())
        {
            MeetingArchive.New(context, AMeeting(meetingId), arriving, Now);
        }

        elapsed.ShouldBeLessThan(
            TimeSpan.FromMilliseconds(CorpusDatabase.BusyTimeoutMilliseconds / 2.0),
            "a second writer should not be kept waiting on a lock the copy has not yet taken");

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).WhenARecordingEnds().ShouldBe(PostRecordingAction.Transcribe);
    }

    public void Dispose() => corpus.Dispose();
}
