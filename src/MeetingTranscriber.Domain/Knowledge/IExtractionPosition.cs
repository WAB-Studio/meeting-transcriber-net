
namespace MeetingTranscriber.Domain.Knowledge;

public interface IExtractionPosition
{
    Guid ExtractionRunId { get; }

    int Ordinal { get; }
}
