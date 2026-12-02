using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording;

// What a screen or a background reader says rather than throws over. Closed on purpose: anything
// left out is a defect, which the App's CommandGuard writes to the crash record. Not
// InvalidOperationException for that reason; ClassificationException, its one subclass here, is
// the classification tree refusing something a person just typed.
public static class ScreenFailures
{
    public static bool Reportable(Exception thrown) => thrown
        is IOException
        or UnauthorizedAccessException
        or SqliteException
        or DbUpdateException
        or AudioCaptureException
        or RecordingException
        or ClassificationException
        or RenderException
        or DeepgramResponseException;
}
