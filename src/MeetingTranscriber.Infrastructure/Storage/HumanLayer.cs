using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

public sealed class HumanLayer(CorpusDbContext context, TimeProvider clock)
{
    public HumanLayer(CorpusDbContext context, UtcTimestamp at)
        : this(context, new Frozen(at))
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
        ArgumentNullException.ThrowIfNull(parent);
        MustBeFreeBeside(parent.Id, name, itself: null);

        var node = Node.Under(Guid.NewGuid(), parent, kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    public Node? Rename(Node node, string name)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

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

    public void Remove(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);

        using var removing = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        if (context.Nodes.Find(node.Id) is not { } stored)
        {
            return;
        }

        var what = Pointing(
            (context.Nodes.Count(child => child.ParentId == stored.Id), "thing under it", "things under it"),
            (context.MeetingNodes.Count(link => link.NodeId == stored.Id),
                "meeting filed under it", "meetings filed under it"),
            (context.Affiliations.Count(spell => spell.OrganizationId == stored.Id),
                "person at it", "people at it"),
            (context.TerminologyCorrections.Count(fix => fix.NodeId == stored.Id),
                "correction scoped to it", "corrections scoped to it"),
            (context.TemplateNodes.Count(row => row.NodeId == stored.Id),
                "classification put by that files under it", "classifications put by that file under it"));

        if (what.Length > 0)
        {
            throw new ClassificationException(
                $"'{stored.Name}' is still in use and nothing was removed: {what}. Take those off it first.");
        }

        context.Nodes.Remove(stored);
        context.SaveChanges();
        removing?.Commit();
    }

    public MeetingNode Link(Guid meetingId, Node node, MeetingNodeRole role)
    {
        ArgumentNullException.ThrowIfNull(node);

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
        ArgumentNullException.ThrowIfNull(node);

        if (context.MeetingNodes.Find(meetingId, node.Id, role) is { } link)
        {
            context.MeetingNodes.Remove(link);
            context.SaveChanges();
        }
    }

    public MeetingTemplate Keep(string name, MeetingFiling filing)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(filing);

        name = name.Trim();
        var links = filing.Links;
        var named = filing.Named;
        if (links.Count == 0 && named.Count == 0)
        {
            throw new ClassificationException(
                $"'{name}' would keep nothing: what was handed over links nothing and names nobody.");
        }

        using var keeping = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        foreach (var node in links.Select(link => link.Node).Distinct())
        {
            if (!context.Nodes.Any(stored => stored.Id == node))
            {
                throw new ArgumentException($"This corpus holds no node {node}.");
            }
        }

        foreach (var person in named.Select(naming => naming.Person).Distinct())
        {
            if (!context.People.Any(stored => stored.Id == person))
            {
                throw new ArgumentException($"This corpus holds no person {person}.");
            }
        }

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

        context.TemplateNodes.AddRange(links.Select(link => new TemplateNode
        {
            TemplateId = template.Id,
            NodeId = link.Node,
            Role = link.Role,
        }));
        context.TemplatePeople.AddRange(named.Select(naming => new TemplatePerson
        {
            TemplateId = template.Id,
            PersonId = naming.Person,
            Role = naming.Role,
        }));

        context.SaveChanges();
        keeping?.Commit();
        return template;
    }

    public MeetingTemplate? Rename(MeetingTemplate kept, string name)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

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
        ArgumentNullException.ThrowIfNull(kept);

        if (context.Templates.Find(kept.Id) is { } stored)
        {
            context.Templates.Remove(stored);
            context.SaveChanges();
        }
    }

    public Person? Me()
    {
        var flagged = context.People.Where(person => person.IsMe).Take(2).ToArray();
        return flagged.Length == 1 ? flagged[0] : null;
    }

    public Person ThisIsMe(string displayName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        var name = displayName.Trim();
        var now = Now;
        var flagged = context.People
            .Where(person => person.IsMe)
            .OrderBy(person => person.CreatedAt)
            .ThenBy(person => person.Id)
            .ToArray();

        foreach (var other in flagged.Skip(1))
        {
            other.IsMe = false;
            other.UpdatedAt = now;
        }

        if (flagged.FirstOrDefault() is { } me)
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

    public SpeakerAssignment? SettleTheMicrophone(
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
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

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
        ArgumentNullException.ThrowIfNull(person);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        if (context.People.Find(person.Id) is not { } stored)
        {
            return null;
        }

        stored.DisplayName = displayName;
        stored.UpdatedAt = Now;
        context.SaveChanges();
        return stored;
    }

    public void ThisIsMe(Person person)
    {
        ArgumentNullException.ThrowIfNull(person);

        var now = Now;
        foreach (var other in context.People.Where(candidate => candidate.IsMe).ToArray())
        {
            if (other.Id == person.Id)
            {
                continue;
            }

            other.IsMe = false;
            other.UpdatedAt = now;
        }

        person.IsMe = true;
        person.UpdatedAt = now;
        context.SaveChanges();
    }

    public void Remove(Person person)
    {
        ArgumentNullException.ThrowIfNull(person);

        using var removing = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        if (context.People.Find(person.Id) is not { } stored)
        {
            return;
        }

        var what = Pointing(
            (context.MeetingPeople.Count(row => row.PersonId == stored.Id),
                "meeting that names them", "meetings that name them"),
            (context.SpeakerAssignments.Count(row => row.PersonId == stored.Id),
                "voice resolved onto them", "voices resolved onto them"),
            (context.Affiliations.Count(spell => spell.PersonId == stored.Id),
                "organization they are at", "organizations they are at"),
            (context.Decisions.Count(settled => settled.DecidedByPersonId == stored.Id),
                "decision they made", "decisions they made"),
            (context.ActionItemProgress.Count(owned => owned.OwnerPersonId == stored.Id),
                "action they own", "actions they own"),
            (context.TemplatePeople.Count(row => row.PersonId == stored.Id),
                "classification put by that names them", "classifications put by that name them"));

        if (what.Length > 0)
        {
            throw new ClassificationException(
                $"'{stored.DisplayName}' is still named in this corpus and nothing was removed: {what}. "
                + "Take those off them first.");
        }

        context.People.Remove(stored);
        context.SaveChanges();
        removing?.Commit();
    }

    private static string Pointing(params (int Count, string One, string Many)[] counted) =>
        string.Join(", ", counted
            .Where(kind => kind.Count > 0)
            .Select(kind => $"{kind.Count} {(kind.Count == 1 ? kind.One : kind.Many)}"));

    public Affiliation Join(Person person, Node organization, UtcTimestamp? from = null)
    {
        var affiliation = Affiliation.At(Guid.NewGuid(), person, organization, Now, from);
        context.Affiliations.Add(affiliation);
        context.SaveChanges();
        return affiliation;
    }

    public void Leave(Affiliation affiliation, UtcTimestamp at)
    {
        ArgumentNullException.ThrowIfNull(affiliation);

        affiliation.Ended(at);
        context.SaveChanges();
    }

    public MeetingPerson Name(Guid meetingId, Person person, MeetingPersonRole role)
    {
        ArgumentNullException.ThrowIfNull(person);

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
        ArgumentNullException.ThrowIfNull(person);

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
        ArgumentException.ThrowIfNullOrWhiteSpace(speakerLabel);
        ArgumentNullException.ThrowIfNull(person);

        var existing = context.SpeakerAssignments.Find(meetingId, speakerLabel);
        if (existing is not null)
        {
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
        ArgumentException.ThrowIfNullOrWhiteSpace(speakerLabel);

        if (context.SpeakerAssignments.Find(meetingId, speakerLabel) is { } assignment)
        {
            context.SpeakerAssignments.Remove(assignment);
            context.SaveChanges();
        }
    }

    public int ForgetVoicesNoTurnHas(Guid meetingId)
    {
        var gone = context.SpeakerAssignments
            .Where(row => row.MeetingId == meetingId
                && !context.Utterances.Any(turn =>
                    turn.MeetingId == meetingId && turn.SpeakerLabel == row.SpeakerLabel))
            .ExecuteDelete();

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
        ArgumentException.ThrowIfNullOrWhiteSpace(wrongText);
        ArgumentException.ThrowIfNullOrWhiteSpace(correctText);

        if (under is not null && meetingId is not null)
        {
            throw new ArgumentException(
                $"'{wrongText}' cannot be scoped to both '{under.Name}' and one meeting; a correction has one scope or none.",
                nameof(meetingId));
        }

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

    public void Recorrect(TerminologyCorrection correction, string correctText, TerminologyMatchMode matchMode)
    {
        ArgumentNullException.ThrowIfNull(correction);
        ArgumentException.ThrowIfNullOrWhiteSpace(correctText);

        correction.CorrectText = correctText;
        correction.MatchMode = matchMode;
        context.SaveChanges();
    }

    public void Drop(TerminologyCorrection correction)
    {
        ArgumentNullException.ThrowIfNull(correction);

        context.TerminologyCorrections.Remove(correction);
        context.SaveChanges();
    }

    public ActionItemProgress Mark(
        Guid extractionRunId,
        int ordinal,
        ActionItemState state,
        Person? owner = null)
    {
        var progress = context.ActionItemProgress.Find(extractionRunId, ordinal);
        if (progress is null)
        {
            progress = new ActionItemProgress { ExtractionRunId = extractionRunId, Ordinal = ordinal };
            context.ActionItemProgress.Add(progress);
        }

        progress.State = state;
        progress.OwnerPersonId = owner?.Id;
        progress.UpdatedAt = Now;
        context.SaveChanges();
        return progress;
    }

    public void ShowSummary(Guid meetingId, Guid extractionRunId)
    {
        var run = context.ExtractionRuns.SingleOrDefault(candidate =>
            candidate.Id == extractionRunId && candidate.MeetingId == meetingId);

        if (run is not { AcceptedAt: not null })
        {
            throw new MeetingStageException(
                $"Meeting {meetingId} was never given a summary {extractionRunId}, so there is none to put back.");
        }

        run.ChosenAt = Now;
        context.SaveChanges();
    }

    public void Describe(Meeting meeting, string? title, string? notes)
    {
        ArgumentNullException.ThrowIfNull(meeting);

        using var edit = context.Database.CurrentTransaction is null
            ? context.Database.BeginTransaction()
            : null;

        var now = Now;
        meeting.Title = title;
        meeting.Context = notes;
        meeting.UpdatedAt = now;
        context.SaveChanges();

        MeetingManifest.Write(context, meeting.Id, now);

        edit?.Commit();
    }

    private sealed class Frozen(UtcTimestamp at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at.Value;
    }
}
