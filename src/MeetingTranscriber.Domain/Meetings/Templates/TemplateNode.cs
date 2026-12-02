using MeetingTranscriber.Domain.Meetings.Classification;

namespace MeetingTranscriber.Domain.Meetings.Templates;

public class TemplateNode
{
    public Guid TemplateId { get; set; }

    public Guid NodeId { get; set; }

    public MeetingNodeRole Role { get; set; }
}
