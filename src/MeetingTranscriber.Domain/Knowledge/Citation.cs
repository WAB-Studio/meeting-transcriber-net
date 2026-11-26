using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Knowledge;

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
