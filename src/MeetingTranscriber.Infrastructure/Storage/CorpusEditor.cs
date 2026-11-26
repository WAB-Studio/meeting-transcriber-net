using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class CorpusEditor(CorpusDbContext context, TimeProvider clock)
{
    public CorpusEditor(CorpusDbContext context, UtcTimestamp at)
        : this(context, new FrozenClock(at))
    {
    }

    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    public Node Root(NodeKind kind, string name)
    {
        MustBeFreeBeside(null, name, itself: null);

        var node = Node.Root(Guid.NewGuid(), kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    public Node Under(Node parent, NodeKind kind, string name)
    {
        MustBeFreeBeside(parent.Id, name, itself: null);

        var node = Node.Under(Guid.NewGuid(), parent, kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    public Node? Rename(Node node, string name)
    {
        if (context.Nodes.Find(node.Id) is not { } stored)
        {
            return null;
        }

        MustBeFreeBeside(stored.ParentId, name, itself: stored.Id);

        stored.Name = name;
        stored.UpdatedAt = Now;
        context.SaveChanges();
        return stored;
    }

    private void MustBeFreeBeside(Guid? parentId, string name, Guid? itself)
    {
        var mine = itself ?? Guid.Empty;

        var beside = parentId is { } under
            ? context.Nodes.Where(other => other.ParentId == under)
            : context.Nodes.Where(other => other.ParentId == null);

        if (beside.Any(other => other.Name == name && other.Id != mine))
        {
            throw new ClassificationException(
                parentId is null
                    ? $"There is already something called '{name}' at the top of the tree."
                    : $"There is already something called '{name}' in the same place.");
        }
    }

    public MeetingNode Link(Guid meetingId, Node node, MeetingNodeRole role)
    {
        var existing = context.MeetingNodes.Find(meetingId, node.Id, role);
        if (existing is not null)
        {
            return existing;
        }

        var link = new MeetingNode
        {
            MeetingId = meetingId,
            NodeId = node.Id,
            Role = role,
            CreatedAt = Now,
        };

        context.MeetingNodes.Add(link);
        context.SaveChanges();
        return link;
    }

    public void Unlink(Guid meetingId, Node node, MeetingNodeRole role)
    {
        if (context.MeetingNodes.Find(meetingId, node.Id, role) is { } link)
        {
            context.MeetingNodes.Remove(link);
            context.SaveChanges();
        }
    }

    // One SaveChanges, so replacing what a template keeps is atomic without a transaction of its own.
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

    public Person? Me() => context.People.FirstOrDefault(person => person.IsMe);

    public Person SetMe(string displayName)
    {
        var name = displayName.Trim();
        var now = Now;

        if (Me() is { } me)
        {
            me.DisplayName = name;
            me.UpdatedAt = now;
            context.SaveChanges();
            return me;
        }

        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            IsMe = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.People.Add(person);
        context.SaveChanges();
        return person;
    }

    public SpeakerAssignment? AssignMicrophone(
        Guid meetingId,
        SourceProfile profile,
        IEnumerable<SpeechSegment> segments)
    {
        if (Speakers.Resolve(profile, segments) is not { } mine || Me() is not { } me)
        {
            return null;
        }

        return Assign(meetingId, mine, me, SpeakerAssignmentSource.Channel);
    }

    public Person Add(string displayName)
    {
        var now = Now;
        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = displayName,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.People.Add(person);
        context.SaveChanges();
        return person;
    }

    public Person? Rename(Person person, string displayName)
    {
        if (context.People.Find(person.Id) is not { } stored)
        {
            return null;
        }

        stored.DisplayName = displayName;
        stored.UpdatedAt = Now;
        context.SaveChanges();
        return stored;
    }

    public Affiliation Join(Person person, Node organization, UtcTimestamp? from = null)
    {
        var affiliation = Affiliation.At(Guid.NewGuid(), person, organization, Now, from);
        context.Affiliations.Add(affiliation);
        context.SaveChanges();
        return affiliation;
    }

    public MeetingPerson Name(Guid meetingId, Person person, MeetingPersonRole role)
    {
        var existing = context.MeetingPeople.Find(meetingId, person.Id, role);
        if (existing is not null)
        {
            return existing;
        }

        var named = new MeetingPerson
        {
            MeetingId = meetingId,
            PersonId = person.Id,
            Role = role,
            CreatedAt = Now,
        };

        context.MeetingPeople.Add(named);
        context.SaveChanges();
        return named;
    }

    public void Unname(Guid meetingId, Person person, MeetingPersonRole role)
    {
        if (context.MeetingPeople.Find(meetingId, person.Id, role) is { } named)
        {
            context.MeetingPeople.Remove(named);
            context.SaveChanges();
        }
    }

    public SpeakerAssignment Assign(
        Guid meetingId,
        string speakerLabel,
        Person person,
        SpeakerAssignmentSource assignedBy = SpeakerAssignmentSource.Person)
    {
        var existing = context.SpeakerAssignments.Find(meetingId, speakerLabel);
        if (existing is not null)
        {
            // The microphone's own answer never overrides a name a person gave.
            if (assignedBy is SpeakerAssignmentSource.Channel
                && existing.AssignedBy is SpeakerAssignmentSource.Person)
            {
                return existing;
            }

            existing.PersonId = person.Id;
            existing.AssignedBy = assignedBy;
            existing.AssignedAt = Now;
            context.SaveChanges();
            return existing;
        }

        var assignment = new SpeakerAssignment
        {
            MeetingId = meetingId,
            SpeakerLabel = speakerLabel,
            PersonId = person.Id,
            AssignedBy = assignedBy,
            AssignedAt = Now,
        };

        context.SpeakerAssignments.Add(assignment);
        context.SaveChanges();
        return assignment;
    }

    public void Unassign(Guid meetingId, string speakerLabel)
    {
        if (context.SpeakerAssignments.Find(meetingId, speakerLabel) is { } assignment)
        {
            context.SpeakerAssignments.Remove(assignment);
            context.SaveChanges();
        }
    }

    public int RemoveUnusedAssignments(Guid meetingId)
    {
        var gone = context.SpeakerAssignments
            .Where(row => row.MeetingId == meetingId
                && !context.Utterances.Any(turn =>
                    turn.MeetingId == meetingId && turn.SpeakerLabel == row.SpeakerLabel))
            .ExecuteDelete();

        // ExecuteDelete bypasses the change tracker; rows it already holds would be saved back.
        foreach (var read in context.ChangeTracker.Entries<SpeakerAssignment>()
            .Where(entry => entry.State is EntityState.Unchanged
                && entry.Entity.MeetingId == meetingId)
            .ToArray())
        {
            read.State = EntityState.Detached;
        }

        return gone;
    }

    public TerminologyCorrection Correct(
        string wrongText,
        string correctText,
        TerminologyMatchMode matchMode = TerminologyMatchMode.Exact,
        Node? under = null,
        Guid? meetingId = null)
    {
        var correction = new TerminologyCorrection
        {
            Id = Guid.NewGuid(),
            NodeId = under?.Id,
            MeetingId = meetingId,
            WrongText = wrongText,
            CorrectText = correctText,
            MatchMode = matchMode,
            CreatedAt = Now,
        };

        context.TerminologyCorrections.Add(correction);
        context.SaveChanges();
        return correction;
    }

    public void Drop(TerminologyCorrection correction)
    {
        context.TerminologyCorrections.Remove(correction);
        context.SaveChanges();
    }

    public void ShowSummary(Guid meetingId, Guid extractionRunId)
    {
        context.ExtractionRuns.Single(run => run.Id == extractionRunId && run.MeetingId == meetingId).ChosenAt = Now;
        context.SaveChanges();
    }

    // The manifest carries the title, so the row and the card change together or not at all.
    public void Rename(Meeting meeting, string? title)
    {
        using var edit = context.Database.BeginTransaction();

        var now = Now;
        meeting.Title = title;
        meeting.UpdatedAt = now;
        context.SaveChanges();

        MeetingManifest.Write(context, meeting.Id, now);

        edit.Commit();
    }
}

internal sealed class FrozenClock(UtcTimestamp at) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => at.Value;
}
