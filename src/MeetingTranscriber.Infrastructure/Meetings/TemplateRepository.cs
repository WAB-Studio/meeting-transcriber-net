using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Templates;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Meetings;

public sealed class TemplateRepository(CorpusDbContext context, TimeProvider clock)
{
    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public MeetingTemplate Keep(string name, MeetingFiling filing)
    {
        name = name.Trim();

        var template = context.Templates.FirstOrDefault(row => row.Name == name);
        if (template is null)
        {
            template = new MeetingTemplate { Id = Guid.NewGuid(), Name = name, CreatedAt = Now };
            context.Templates.Add(template);
        }
        else
        {
            context.TemplateNodes.RemoveRange(context.TemplateNodes.Where(row => row.TemplateId == template.Id));
            context.TemplatePeople.RemoveRange(context.TemplatePeople.Where(row => row.TemplateId == template.Id));
        }

        context.TemplateNodes.AddRange(filing.Links.Select(link => new TemplateNode
        {
            TemplateId = template.Id,
            NodeId = link.Node,
            Role = link.Role,
        }));
        context.TemplatePeople.AddRange(filing.Named.Select(naming => new TemplatePerson
        {
            TemplateId = template.Id,
            PersonId = naming.Person,
            Role = naming.Role,
        }));

        context.SaveChanges();
        return template;
    }

    public MeetingTemplate? Rename(MeetingTemplate kept, string name)
    {
        name = name.Trim();

        if (context.Templates.Find(kept.Id) is not { } stored)
        {
            return null;
        }

        if (context.Templates.Any(row => row.Name == name && row.Id != stored.Id))
        {
            throw new ClassificationException($"There is already a classification put by under '{name}'.");
        }

        stored.Name = name;
        context.SaveChanges();
        return stored;
    }

    public void Discard(MeetingTemplate kept)
    {
        if (context.Templates.Find(kept.Id) is { } stored)
        {
            context.Templates.Remove(stored);
            context.SaveChanges();
        }
    }
}
