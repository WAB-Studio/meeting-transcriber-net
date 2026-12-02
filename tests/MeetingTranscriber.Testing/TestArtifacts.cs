using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

public static class TestArtifacts
{
    public static Artifact WriteText(
        CorpusDbContext context,
        Guid meetingId,
        ArtifactKind kind,
        string relativePath,
        UtcTimestamp now,
        string text) =>
        DurableArtifact.WriteAllText(context, meetingId, now, (kind, relativePath, text))[0];
}
