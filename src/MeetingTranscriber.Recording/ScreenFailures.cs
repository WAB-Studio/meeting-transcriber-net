using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording;

// What a screen or a background reader says rather than throws over. Closed on purpose: anything
// left out is a defect, which the App's CommandGuard writes to the crash record. Not
// InvalidOperationException for that reason; LabelException, its one subclass here, is the label
// tree refusing something a person just did.
public static class ScreenFailures
{
    public static bool Reportable(Exception thrown) => thrown
        is IOException
        or UnauthorizedAccessException
        or SqliteException
        or DbUpdateException
        or AudioCaptureException
        or RecordingException
        or LabelException
        or RenderException
        or DeepgramResponseException;
}
