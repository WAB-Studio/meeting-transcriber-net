namespace MeetingTranscriber.Domain.Artifacts;

public enum ArtifactKind
{
    SpoolBlock = 1,

    Audio = 2,

    DeepgramResponse = 3,

    Extraction = 4,

    Manifest = 5,

    Transcript = 6,
    Utterances = 7,
    Summary = 8,
}
