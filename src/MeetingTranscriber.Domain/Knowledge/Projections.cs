using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

public interface IExtractionPosition
{
    Guid ExtractionRunId { get; }

    int Ordinal { get; }
}

public class Utterance
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public int Ordinal { get; set; }

    public Duration Start { get; set; }

    public Duration End { get; set; }

    public AudioChannel? Channel { get; set; }

    public required string SpeakerLabel { get; set; }

    public required string Text { get; set; }

    public double? Confidence { get; set; }
}

public class Citation
{
    public Guid MeetingId { get; set; }

    public int UtteranceOrdinal { get; set; }

    public Duration Start { get; set; }

    public Duration End { get; set; }

    public required string SpeakerLabel { get; set; }

    public required string QuotedText { get; set; }

    public required string SourceArtifactSha256 { get; set; }
}

public class Summary
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public string? Abstract { get; set; }

    public string? Body { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}

public class Decision : IExtractionPosition
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public required string Statement { get; set; }

    public Guid? DecidedByPersonId { get; set; }

    public required Citation Evidence { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}

public class ActionItem : IExtractionPosition
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public required string Statement { get; set; }

    public DateOnly? DueDate { get; set; }

    public required Citation Evidence { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}

public class TurnSource
{
    public Guid MeetingId { get; set; }

    public Guid ResponseArtifactId { get; set; }

    public UtcTimestamp ProjectedAt { get; set; }
}

public class OpenQuestion : IExtractionPosition
{
    public Guid Id { get; set; }

    public Guid MeetingId { get; set; }

    public Guid ExtractionRunId { get; set; }

    public int Ordinal { get; set; }

    public required string Question { get; set; }

    public required Citation Evidence { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}
