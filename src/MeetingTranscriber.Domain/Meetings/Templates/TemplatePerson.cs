using MeetingTranscriber.Domain.Meetings.Classification;

namespace MeetingTranscriber.Domain.Meetings.Templates;

public class TemplatePerson
{
    public Guid TemplateId { get; set; }

    public Guid PersonId { get; set; }

    public MeetingPersonRole Role { get; set; }
}
