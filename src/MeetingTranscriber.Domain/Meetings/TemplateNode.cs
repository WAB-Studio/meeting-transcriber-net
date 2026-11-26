namespace MeetingTranscriber.Domain.Meetings;

public class TemplateNode
{
    public Guid TemplateId { get; set; }

    public Guid NodeId { get; set; }

    public MeetingNodeRole Role { get; set; }
}
