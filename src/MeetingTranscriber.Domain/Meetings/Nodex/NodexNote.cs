using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Nodex;

// A meeting's note in Nodex and whether it still owes Nodex a write: the outbox the sync drains.
public class NodexNote
{
    public Guid MeetingId { get; set; }

    // Fixed when the note is created: Nodex cannot rename a note.
    public string? Title { get; set; }

    public string? NoteId { get; set; }

    // The version as Nodex wrote it (JSON), handed back as the next write's baseVersion.
    public string? Version { get; set; }

    // Everything from the "## Anexos" heading to the end as last written, so a write nobody raced keeps it.
    public string? Annexes { get; set; }

    public UtcTimestamp? PendingSince { get; set; }

    public UtcTimestamp? NextTryAt { get; set; }

    public int Tries { get; set; }

    public UtcTimestamp? SyncedAt { get; set; }

    public string? LastError { get; set; }
}
