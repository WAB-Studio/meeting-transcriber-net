using System.Net;
using System.Text.Json;

using MeetingTranscriber.Domain.Meetings.Nodex;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Nodex;

public sealed record NodexPass(int Written, bool KeyRefused);

// Drains the outbox into Nodex. A trigger only marks a meeting pending, so a mark outlives a restart; a
// write that fails is tried again later, waiting longer each time, and a key Nodex refuses ends the pass
// with every mark still standing, so nothing is dropped until the key is fixed.
public static class NodexSync
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    private const int MostConflicts = 3;

    private sealed record Wrote(string Title, string NoteId, JsonElement Version);

    public static async Task RunAsync(
        DirectoryInfo root,
        Func<NodexAccount?> account,
        Func<NodexAccount, INodexNotes> connect,
        TimeProvider clock,
        Action keyRefused,
        CancellationToken stopping)
    {
        NodexAccount? refused = null;

        try
        {
            while (true)
            {
                try
                {
                    // A refused key is not offered again until somebody keeps another.
                    if (CorpusDatabase.HoldsACorpus(root) && account() is { } current && current != refused
                        && (await SyncDueAsync(root, connect(current), clock, TimeZoneInfo.Local, stopping).ConfigureAwait(false)).KeyRefused)
                    {
                        refused = current;
                        keyRefused();
                    }
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception thrown) when (thrown is not OutOfMemoryException)
                {
                    // Tried again at the next poll.
                }

                await Task.Delay(PollInterval, clock, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
        }
    }

    public static async Task<NodexPass> SyncDueAsync(
        DirectoryInfo root, INodexNotes notes, TimeProvider clock, TimeZoneInfo zone, CancellationToken stopping)
    {
        var now = Now(clock);
        NodexNote[] due;
        using (var context = CorpusDatabase.Open(root))
        {
            due = [.. context.NodexNotes.AsNoTracking()
                .Where(note => note.PendingSince != null)
                .ToArray()
                .Where(note => note.NextTryAt is not { } next || next <= now)
                .OrderBy(note => note.PendingSince)];
        }

        var written = 0;
        foreach (var note in due)
        {
            try
            {
                Settle(root, note, await WriteAsync(root, notes, note, clock, zone, stopping).ConfigureAwait(false), clock);
                written++;
            }
            catch (Exception thrown) when (KeyRefused(thrown))
            {
                Fail(root, note.MeetingId, "Nodex refused the key (401).", clock, waits: false);
                return new NodexPass(written, KeyRefused: true);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception thrown) when (thrown is not OutOfMemoryException)
            {
                Fail(root, note.MeetingId, thrown.Message, clock, waits: true);
            }
        }

        return new NodexPass(written, KeyRefused: false);
    }

    private static async Task<Wrote?> WriteAsync(
        DirectoryInfo root, INodexNotes notes, NodexNote note, TimeProvider clock, TimeZoneInfo zone, CancellationToken stopping)
    {
        NodexNoteContent? content;
        using (var context = CorpusDatabase.Open(root))
        {
            content = NodexNoteContent.Of(context, note.MeetingId, zone, clock);
        }

        // No summary shown any more (its transcript was removed): Nodex keeps what it has.
        if (content is null)
        {
            return null;
        }

        return note.NoteId is null
            ? await CreateAsync(notes, content, stopping).ConfigureAwait(false)
            : await ReplaceAsync(root, notes, note, content, stopping).ConfigureAwait(false);
    }

    private static async Task<Wrote> CreateAsync(INodexNotes notes, NodexNoteContent content, CancellationToken stopping)
    {
        foreach (var title in content.Titles())
        {
            var written = await notes.WriteAsync(title, content.Body(title), content.Folder, null, stopping).ConfigureAwait(false);
            if (written is NoteWritten.Saved saved)
            {
                return new Wrote(title, saved.NoteId, saved.Version);
            }

            if (written is not NoteWritten.TitleTaken)
            {
                throw Refusal(written);
            }
        }

        throw new InvalidOperationException("Every title offered for the note is already taken in Nodex.");
    }

    private static async Task<Wrote> ReplaceAsync(
        DirectoryInfo root, INodexNotes notes, NodexNote note, NodexNoteContent content, CancellationToken stopping)
    {
        var version = JsonDocument.Parse(note.Version!).RootElement.Clone();

        // The meeting was renamed: the note follows under the first title Nodex takes, as at creation.
        var title = content.Titles().Contains(note.Title!) ? note.Title : null;
        var offered = new Queue<string>(content.Titles());

        for (var conflicts = 0; conflicts <= MostConflicts;)
        {
            var written = title is null
                ? await notes.RenameAsync(note.NoteId!, offered.Peek(), version, stopping).ConfigureAwait(false)
                : await notes.WriteAsync(title, content.Body(title), content.Folder, version, stopping).ConfigureAwait(false);

            switch (written)
            {
                case NoteWritten.Saved saved when title is null:
                    title = offered.Peek();
                    version = saved.Version;
                    // Kept at once: a body write that fails now must not rename the note again from the old title.
                    Renamed(root, note.MeetingId, title, version);
                    break;
                case NoteWritten.Saved saved:
                    return new Wrote(title, saved.NoteId, saved.Version);
                case NoteWritten.Conflict conflict:
                    // The app owns its meeting notes: a change made in Nodex is written over. Nodex keeps
                    // every replaced version, so that edit can still be recovered from the note's web history.
                    version = conflict.Version;
                    conflicts++;
                    break;
                case NoteWritten.TitleTaken when title is null && offered.Count > 1:
                    offered.Dequeue();
                    break;
                case NoteWritten.NotFound:
                    // Deleted in Nodex: the meeting gets a new note.
                    return await CreateAsync(notes, content, stopping).ConfigureAwait(false);
                case var other:
                    throw Refusal(other);
            }
        }

        throw new InvalidOperationException($"The note changed in Nodex on each of {MostConflicts + 1} writes; it is tried again later.");
    }

    private static void Renamed(DirectoryInfo root, Guid meetingId, string title, JsonElement version)
    {
        using var context = CorpusDatabase.Open(root);
        if (context.NodexNotes.Find(meetingId) is { } note)
        {
            note.Title = title;
            note.Version = version.GetRawText();
            context.SaveChanges();
        }
    }

    private static void Settle(DirectoryInfo root, NodexNote read, Wrote? wrote, TimeProvider clock)
    {
        using var context = CorpusDatabase.Open(root);
        if (context.NodexNotes.Find(read.MeetingId) is not { } note)
        {
            return;
        }

        if (wrote is not null)
        {
            note.Title = wrote.Title;
            note.NoteId = wrote.NoteId;
            note.Version = wrote.Version.GetRawText();
            note.SyncedAt = Now(clock);
        }

        // A mark made while this write was on its way stands: the note owes Nodex that change too.
        if (note.PendingSince == read.PendingSince)
        {
            note.PendingSince = null;
        }

        note.Tries = 0;
        note.NextTryAt = null;
        note.LastError = null;
        context.SaveChanges();
    }

    private static void Fail(DirectoryInfo root, Guid meetingId, string error, TimeProvider clock, bool waits)
    {
        using var context = CorpusDatabase.Open(root);
        if (context.NodexNotes.Find(meetingId) is not { } note)
        {
            return;
        }

        note.LastError = error;
        if (waits)
        {
            note.Tries++;
            note.NextTryAt = Now(clock) + Duration.FromTimeSpan(TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, note.Tries - 1))));
        }

        context.SaveChanges();
    }

    private static bool KeyRefused(Exception thrown)
    {
        for (Exception? at = thrown; at is not null; at = at.InnerException)
        {
            if (at is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            {
                return true;
            }
        }

        return false;
    }

    private static InvalidOperationException Refusal(NoteWritten written) => new(written is NoteWritten.Refused refused
        ? $"Nodex refused the note: {refused.Reason}"
        : $"Nodex answered {written.GetType().Name} where it was not expected.");

    private static UtcTimestamp Now(TimeProvider clock) => UtcTimestamp.From(clock.GetUtcNow());
}
