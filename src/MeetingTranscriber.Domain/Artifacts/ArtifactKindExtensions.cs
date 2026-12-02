namespace MeetingTranscriber.Domain.Artifacts;

public static class ArtifactKindExtensions
{
    // Sources cannot be obtained again; derivatives are rebuilt from them (the artifacts.origin CHECK).
    public static ArtifactOrigin OriginOf(this ArtifactKind kind) =>
        kind is ArtifactKind.Transcript or ArtifactKind.Utterances or ArtifactKind.Summary
            ? ArtifactOrigin.Derived
            : ArtifactOrigin.Source;

    // A paid response or extraction is never overwritten: a new attempt is a new file.
    public static bool MayBeReplaced(this ArtifactKind kind) =>
        kind is ArtifactKind.Manifest or ArtifactKind.Transcript or ArtifactKind.Utterances or ArtifactKind.Summary;
}
