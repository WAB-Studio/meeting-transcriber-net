using System.Net;
using System.Text.Json;

using MeetingTranscriber.Domain.Meetings.Nodex;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Nodex;

namespace MeetingTranscriber.Processing.Tests.Nodex;

public sealed class NodexSyncTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    [Fact]
    public async Task A_note_somebody_changed_is_rewritten_over_the_version_Nodex_returned()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Summarised(corpus);
        using (var context = corpus.Open())
        {
            MeetingRows.Add(context, new NodexNote
            {
                MeetingId = meeting,
                Title = "2026-09-25 Campaña lanzamiento",
                NoteId = "n1",
                Version = "1",
                PendingSince = When,
            });
        }

        var nodex = new FakeNodex(
            () => new NoteWritten.Conflict(Json("2")),
            () => new NoteWritten.Saved("n1", Json("3")));

        var pass = await NodexSync.SyncDueAsync(corpus.Root, nodex, new FrozenClock(When), TimeZoneInfo.Utc, TestContext.Current.CancellationToken);

        pass.ShouldBe(new NodexPass(1, KeyRefused: false));
        nodex.Writes.Select(write => write.BaseVersion).ShouldBe(["1", "2"]);
        nodex.Writes[1].Body.ShouldBe(nodex.Writes[0].Body);
        nodex.Writes[1].Body.ShouldContain($"meeting_id: {meeting}");
        nodex.Writes[1].Title.ShouldBe("2026-09-25 Campaña lanzamiento");

        using var reopened = corpus.Open();
        var note = reopened.NodexNotes.Single();
        note.Version.ShouldBe("3");
        note.PendingSince.ShouldBeNull();
        note.LastError.ShouldBeNull();
    }

    [Fact]
    public async Task A_renamed_meeting_renames_its_note_and_writes_the_body_over_the_renamed_version()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Summarised(corpus);
        using (var context = corpus.Open())
        {
            MeetingRows.Add(context, new NodexNote
            {
                MeetingId = meeting,
                Title = "2026-09-25 Reunión",
                NoteId = "n1",
                Version = "4",
                PendingSince = When,
            });
        }

        var nodex = new FakeNodex(
            () => new NoteWritten.Saved("n1", Json("5")),
            () => new NoteWritten.Saved("n1", Json("6")));

        (await NodexSync.SyncDueAsync(corpus.Root, nodex, new FrozenClock(When), TimeZoneInfo.Utc, TestContext.Current.CancellationToken))
            .ShouldBe(new NodexPass(1, KeyRefused: false));

        nodex.Renames.ShouldBe([("n1", "2026-09-25 Campaña lanzamiento", "4")]);
        nodex.Writes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            write => write.Title.ShouldBe("2026-09-25 Campaña lanzamiento"),
            write => write.BaseVersion.ShouldBe("5"));

        using var reopened = corpus.Open();
        var note = reopened.NodexNotes.Single();
        note.Title.ShouldBe("2026-09-25 Campaña lanzamiento");
        note.Version.ShouldBe("6");
    }

    [Fact]
    public async Task A_pending_note_outlives_a_refused_key_and_a_restart()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Summarised(corpus);
        using (var context = corpus.Open())
        {
            NodexOutbox.Queue(context, meeting, When);
            context.SaveChanges();
        }

        var refused = new FakeNodex(() => throw new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized));
        (await NodexSync.SyncDueAsync(corpus.Root, refused, new FrozenClock(When), TimeZoneInfo.Utc, TestContext.Current.CancellationToken))
            .ShouldBe(new NodexPass(0, KeyRefused: true));

        using (var reopened = corpus.Open())
        {
            var waiting = reopened.NodexNotes.Single();
            waiting.PendingSince.ShouldBe(When);
            waiting.NextTryAt.ShouldBeNull();
            waiting.NoteId.ShouldBeNull();
            waiting.LastError.ShouldNotBeNull();
        }

        var accepted = new FakeNodex(() => new NoteWritten.TitleTaken(), () => new NoteWritten.Saved("n9", Json("1")));
        (await NodexSync.SyncDueAsync(corpus.Root, accepted, new FrozenClock(When), TimeZoneInfo.Utc, TestContext.Current.CancellationToken))
            .ShouldBe(new NodexPass(1, KeyRefused: false));

        accepted.Writes.Select(write => write.Title).ShouldBe(["2026-09-25 Campaña lanzamiento", "2026-09-25 Campaña lanzamiento 0900"]);
        accepted.Writes.ShouldAllBe(write => write.BaseVersion == null);

        using var synced = corpus.Open();
        var note = synced.NodexNotes.Single();
        note.NoteId.ShouldBe("n9");
        note.Title.ShouldBe("2026-09-25 Campaña lanzamiento 0900");
        note.PendingSince.ShouldBeNull();
    }

    [Fact]
    public void Every_summarised_meeting_is_queued_and_one_with_no_summary_is_not()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = Summarised(corpus);
        using var context = corpus.Open();
        MeetingRows.Recorded(context, When, ["Nadie resumió esto."], title: "Sin resumen");

        NodexOutbox.QueueEverySummarised(context, When).ShouldBe(1);

        var queued = context.NodexNotes.Single();
        queued.MeetingId.ShouldBe(meeting);
        queued.PendingSince.ShouldBe(When);
    }

    private static Guid Summarised(TemporaryCorpus corpus)
    {
        using var context = corpus.OpenMigrated();
        var meeting = MeetingRows.Recorded(context, When, ["Lanzamos la campaña el viernes."], title: "Campaña: lanzamiento");
        MeetingRows.Extracted(context, meeting, When, When, "Lanzar la campaña el viernes");
        return meeting;
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private sealed class FakeNodex(params Func<NoteWritten>[] answers) : INodexNotes
    {
        private readonly Queue<Func<NoteWritten>> _answers = new(answers);

        public List<(string Title, string Body, string? BaseVersion)> Writes { get; } = [];

        public List<(string NoteId, string Title, string BaseVersion)> Renames { get; } = [];

        public Task<NoteWritten> WriteAsync(string title, string body, string? folder, JsonElement? baseVersion, CancellationToken stopping)
        {
            Writes.Add((title, body, baseVersion?.GetRawText()));
            return Task.FromResult(_answers.Dequeue()());
        }

        public Task<NoteWritten> RenameAsync(string noteId, string title, JsonElement baseVersion, CancellationToken stopping)
        {
            Renames.Add((noteId, title, baseVersion.GetRawText()));
            return Task.FromResult(_answers.Dequeue()());
        }
    }
}
