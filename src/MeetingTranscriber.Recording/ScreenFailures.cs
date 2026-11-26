using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording;

// What a screen or a background reader says rather than throws over. Closed on purpose: the
// handlers asking are async void, so anything left out reaches the dispatcher, which is what a
// defect should do. Not InvalidOperationException for that reason; ClassificationException, its
// one subclass here, is the classification tree refusing something a person just typed.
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
