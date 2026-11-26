namespace MeetingTranscriber.Domain.Meetings;

public class TemplatePerson
{
    public Guid TemplateId { get; set; }

    public Guid PersonId { get; set; }

    public MeetingPersonRole Role { get; set; }
}
