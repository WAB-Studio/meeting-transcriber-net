namespace MeetingTranscriber.Domain.Artifacts;

public static class ArtifactKindExtensions
{
    public static ArtifactOrigin OriginOf(this ArtifactKind kind) => kind switch
    {
        ArtifactKind.SpoolBlock
            or ArtifactKind.Audio
            or ArtifactKind.DeepgramResponse
            or ArtifactKind.Extraction
            or ArtifactKind.Manifest => ArtifactOrigin.Source,
        ArtifactKind.Transcript
            or ArtifactKind.Utterances
            or ArtifactKind.Summary => ArtifactOrigin.Derived,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown artifact kind."),
    };

    public static bool MayBeReplaced(this ArtifactKind kind) => kind switch
    {
        ArtifactKind.Manifest
            or ArtifactKind.Transcript
            or ArtifactKind.Utterances
            or ArtifactKind.Summary => true,
        ArtifactKind.SpoolBlock
            or ArtifactKind.Audio
            or ArtifactKind.DeepgramResponse
            or ArtifactKind.Extraction => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown artifact kind."),
    };
}
