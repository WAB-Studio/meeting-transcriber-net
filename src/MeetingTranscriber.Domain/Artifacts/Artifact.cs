using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Artifacts;

public class Artifact
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public ArtifactKind Kind { get; set; }

    public ArtifactOrigin Origin { get; set; }

    public required string RelativePath { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public UtcTimestamp ConfirmedAt { get; set; }
}
