using System.Text.Json;

namespace MeetingTranscriber.Processing.Nodex;

// Nodex's write_note and rename_note. A key Nodex refuses (401) is an HttpRequestException with that status.
public interface INodexNotes
{
    // Without a base version it creates; with one it replaces the whole note, unless it changed since.
    Task<NoteWritten> WriteAsync(string title, string body, string? folder, JsonElement? baseVersion, CancellationToken stopping);

    // Changes only the title, unless the note changed since; Nodex rewrites the links to it in other notes.
    Task<NoteWritten> RenameAsync(string noteId, string title, JsonElement baseVersion, CancellationToken stopping);
}

public abstract record NoteWritten
{
    private NoteWritten()
    {
    }

    public sealed record Saved(string NoteId, JsonElement Version) : NoteWritten;

    public sealed record TitleTaken : NoteWritten;

    // Somebody wrote the note since its base version.
    public sealed record Conflict(JsonElement Version) : NoteWritten;

    public sealed record NotFound : NoteWritten;

    public sealed record Refused(string Reason) : NoteWritten;
}
