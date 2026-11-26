using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Storage;

/// <summary>
/// The way in for everything a person approves: the classification tree, who is on a meeting, where
/// they belong, which voice is whose, what the transcription gets wrong, where an action stands,
/// the classifications somebody put by under a name, and which of a meeting's summaries it shows.
/// </summary>
/// <remarks>
/// <para>
/// These are the rows <c>docs/corpus.md</c> calls the human layer, and they are the part of the
/// corpus nothing can produce again. A projection can be deleted and rendered from the artifacts;
/// none of this can, which is why it is worth one place that writes it rather than a page of
/// <c>context.Add</c> wherever an edit happens to be handled.
/// </para>
/// <para>
/// What that one place buys is the rules the schema cannot state. A CHECK holds within a row and a
/// key holds across rows that exist at once, so neither can say "exactly one person is the user of
/// this install" — moving that flag is two rows changing together, and a unique index would refuse
/// the half-second between them. Nor can either say that a label a person resolved outranks one the
/// recording guessed, because both are the same row written twice and the database sees only the
/// second. Both live here, and there is nowhere else they could.
/// </para>
/// <para>
/// One edit is one transaction: every method saves, so a failed edit does not take back the one
/// before it, and the two rules above each move more than one row. The caller may be the boundary
/// all the same, and several are: adding a person and putting them where they belong is one act, so
/// the dialogue that does both opens a transaction around the two calls, and a refusal on the second
/// takes the first back rather than leaving the person on disk with nothing on screen pointing at
/// them; <c>MeetingClassificationRepository.Save</c> and <c>MeetingVoices.Save</c> open one around every row a
/// press writes.
/// </para>
/// <para>
/// It reaches the corpus folder, and not because most of it writes files — only
/// <see cref="Describe"/> does. It is because a corpus is a database and a folder, and the title a
/// person types is the one thing a person can change that the folder also carries: the recovery
/// card in <see cref="MeetingManifest"/>. A human layer that could not reach the folder would be
/// one whose renames go stale on disk with nothing able to say so. The folder comes from the
/// corpus itself rather than from whoever constructs this, which is what makes it the folder these
/// rows are in and not one a caller named. A layer above this one, holding the folder and calling
/// <see cref="Describe"/> as its database half, keeps this type about rows and leaves the bug
/// where it was: <see cref="Describe"/> stays public, so the rename that changes the title and not
/// the card is still one call away.
/// </para>
/// </remarks>
public sealed class HumanLayer(CorpusDbContext context, TimeProvider clock)
{
    /// <summary>
    /// One instant that never advances, for a caller holding the instant rather than a clock: a
    /// render, where everything written about one pass carries the instant that pass is. For one
    /// act and never for a session — held across one, every row it wrote would be dated to when it
    /// started.
    /// </summary>
    public HumanLayer(CorpusDbContext context, UtcTimestamp at)
        : this(context, new Frozen(at))
    {
    }

    private UtcTimestamp Now => UtcTimestamp.From(clock.GetUtcNow());

    /// <summary>
    /// Puts a node at the top of a tree of its own — an organization, or a body of work belonging to
    /// nobody in particular.
    /// </summary>
    /// <exception cref="ClassificationException">Another root already carries that name.</exception>
    public Node Root(NodeKind kind, string name)
    {
        MustBeFreeBeside(null, name, itself: null);

        var node = Node.Root(Guid.NewGuid(), kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    /// <summary>Hangs a node one level under another.</summary>
    /// <exception cref="ClassificationException">Something under that parent already carries that name.</exception>
    public Node Under(Node parent, NodeKind kind, string name)
    {
        ArgumentNullException.ThrowIfNull(parent);
        MustBeFreeBeside(parent.Id, name, itself: null);

        var node = Node.Under(Guid.NewGuid(), parent, kind, name, Now);
        context.Nodes.Add(node);
        context.SaveChanges();
        return node;
    }

    /// <summary>
    /// Renames a node and answers with the row it wrote, or <see langword="null"/> when this corpus
    /// no longer holds one. Renaming moves nothing in the tree and nothing that hangs off it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It finds its own row rather than assigning to the node it was handed, and that is not a
    /// defensive habit: the screen that corrects a name read the tree through a context it then
    /// closed — <c>MeetingClassificationRepository.Of</c> reads it <c>AsNoTracking</c> — so assigning to what a
    /// caller hands over would save nothing, report nothing, and let the redraw put the old name
    /// back over the correction.
    /// </para>
    /// <para>
    /// <see langword="null"/> and not a throw for a node that is gone, and that is a decision. A node
    /// somebody removed between a screen drawing it and a person pressing on it is a state this
    /// corpus has, and a screen has a line for it — <c>ThatIsNoLongerHowItWas</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ClassificationException">Something beside it already carries that name.</exception>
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

    /// <summary>
    /// A name no sibling already carries, which is what the tree's two unique indexes say and this
    /// says first.
    /// </summary>
    /// <remarks>
    /// Asked here rather than left to the index, the way <see cref="Correct"/> refuses two scopes
    /// before reaching the CHECK that says the same thing. The reason is the screen: the commonest
    /// correction anybody makes is the second half of a name typed twice — <em>Techsedd</em> beside
    /// <em>TechSed</em> — and left to SQLite that arrives as <c>DbUpdateException</c>, whose message
    /// is "an error occurred while saving the entity changes" and names neither the name nor the
    /// clash. The index still stands behind this and still wins a race between two writers; what
    /// this buys is a sentence somebody can act on for the case that is not a race.
    /// </remarks>
    private void MustBeFreeBeside(Guid? parentId, string name, Guid? itself)
    {
        // Never a node's id, so a node being renamed to what it already says is not a clash with
        // itself, and a node being created has nothing to exclude.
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

    /// <summary>
    /// Drops a node nothing points at. Anything pointing at it is a refusal naming what — this
    /// exists for something nobody used, and it is the one act here that could lose work somebody
    /// did, so it does not cascade, it leaves no meeting unclassified, and it retires nothing
    /// quietly. Removing what this corpus no longer holds is not a failure, the way
    /// <see cref="Unlink"/> and <see cref="Unassign"/> are not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The refusal is in code and the cascade stays in the schema, and that pairing is deliberate:
    /// deleting a meeting has to take its links, and deleting an organization by hand in SQL has to
    /// take the tree under it or leave an orphan nothing goes looking for. What this stops is the
    /// application doing it, which is the only way it ever happens to somebody.
    /// </para>
    /// <para>
    /// Counting and deleting are one transaction, for the reason <c>MeetingClassificationRepository.Save</c> has
    /// one. More than one process opens this corpus, and a check-then-act with the schema's cascade
    /// waiting behind it would let a meeting filed between the last count and the delete be taken by
    /// the very cascade the refusal exists to prevent.
    /// </para>
    /// <para>
    /// A refusal here has a reader on both surfaces: <c>ClassificationException</c> is in
    /// <c>ScreenFailures.Reportable</c> and in <c>Cli.IsRefusal</c>, put there by a screen that
    /// names people rather than one that removes them. What is still missing is a surface offering
    /// removal at all, so nothing a person can press reaches this yet.
    /// </para>
    /// </remarks>
    /// <exception cref="ClassificationException">Something points at it, and the message says what.</exception>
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

    /// <summary>
    /// Says a meeting relates to a node, and which way. A meeting has as many of these as it needs,
    /// and saying the same thing twice changes nothing rather than failing.
    /// </summary>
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

    /// <summary>
    /// Takes one link off, leaving the others. Unlinking what was never linked is not an error: the
    /// caller asked for the meeting not to be work of that node, and it is not.
    /// </summary>
    public void Unlink(Guid meetingId, Node node, MeetingNodeRole role)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (context.MeetingNodes.Find(meetingId, node.Id, role) is { } link)
        {
            context.MeetingNodes.Remove(link);
            context.SaveChanges();
        }
    }

    /// <summary>
    /// Puts a classification filled by hand by, under a name, to file a meeting with again. Putting
    /// one by under a name already used replaces what that one holds, which is how it is edited.
    /// </summary>
    /// <remarks>
    /// Only the deepest node of each path is kept, as <see cref="MeetingFiling.Links"/> says, so a
    /// classification put by files a meeting exactly as the one it came from was filed. A node or a
    /// person the corpus does not hold is refused before anything is written.
    /// </remarks>
    /// <exception cref="ClassificationException">What was handed over links nothing and names nobody.</exception>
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

    /// <summary>
    /// Changes the name a classification was put by under, or answers <c>null</c> when it is gone.
    /// </summary>
    /// <exception cref="ClassificationException">Another classification already carries the name.</exception>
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

    /// <summary>
    /// Throws a classification that was put by away, and what it held with it. No meeting is
    /// reached: none records which one filled it. Discarding one that is gone is not a failure.
    /// </summary>
    public void Discard(MeetingTemplate kept)
    {
        ArgumentNullException.ThrowIfNull(kept);

        if (context.Templates.Find(kept.Id) is { } stored)
        {
            context.Templates.Remove(stored);
            context.SaveChanges();
        }
    }

    /// <summary>
    /// Who is using this install, or <c>null</c> while nobody has said. Nobody is a first-class
    /// answer and not a missing row: it is what the screen that asks reads to know it still has to,
    /// and what leaves the microphone's own voice unresolved until somebody answers.
    /// </summary>
    /// <remarks>
    /// Two rows carrying the flag read as nobody, and that is the third answer this deliberately
    /// does not have. Reading whichever the query returned first would put one person's name on
    /// the other's words; throwing would take the application down out of the window that asks the
    /// question, over a row. Nobody already means "there is nothing here to settle a voice onto",
    /// which is exactly true of a corpus that cannot say which of two people is using it — and it
    /// is the answer that repairs itself, because the screen goes back to asking and
    /// <see cref="ThisIsMe(string)"/> leaves exactly one row flagged whatever it walked in on.
    /// </remarks>
    public Person? Me()
    {
        var flagged = context.People.Where(person => person.IsMe).Take(2).ToArray();
        return flagged.Length == 1 ? flagged[0] : null;
    }

    /// <summary>
    /// Answers who is using this install, and leaves exactly one person carrying that. Asked once
    /// because the answer is kept: the first answer names them, and every one after it corrects
    /// that same person's name rather than naming a second person.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A correction and not a new person, and the difference reaches every meeting already
    /// recorded. Turns carry the label the provider wrote and never a name, so the name a citation
    /// reads is this row's — which means fixing a typo here fixes it in every meeting, and is what
    /// somebody editing this expects. Handing the flag to a second row instead would leave the
    /// first standing on the meetings that cite it, so a corpus with one user would grow a person
    /// per correction and old citations would keep the misspelling.
    /// </para>
    /// <para>
    /// It reads every flagged row rather than the one it expects, and clears the rest in the same
    /// save, which is the other half of <see cref="ThisIsMe(Person)"/>'s invariant rather than a
    /// second place holding it: this cannot raise the number of rows carrying the flag, only lower
    /// it to one. A corpus that ever grew two — nothing in this application can produce one, and
    /// SQLite cannot refuse it, for the reason that method gives — is therefore repaired by being
    /// answered rather than left as one <see cref="Me"/> reads as nobody for good.
    /// </para>
    /// <para>
    /// The name is trimmed here and not at the screen. It is rendered into the heading of every
    /// turn this person spoke, so the one place that cannot be skipped by a second caller is the
    /// one that writes it.
    /// </para>
    /// </remarks>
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

        // Written here rather than through Add and ThisIsMe in turn, which would be two saves and
        // a moment in between where this corpus holds a person nothing says anything about.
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

    /// <summary>
    /// Settles the voice the microphone caught onto whoever is using this install, and answers
    /// with what it settled or <c>null</c> for the meetings where it settles nothing.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two things have to be true and neither is guessed at. The recording has to settle a label
    /// by itself — one speaker on the microphone channel, which is the whole of what
    /// <c>Speakers.Resolve</c> will hand out — and somebody has to have said who is using this
    /// install. Missing either, the label stays unresolved and reads as the label, which is what
    /// every other speaker in the meeting does until a person says who they are.
    /// </para>
    /// <para>
    /// Called wherever a meeting's turns are derived, and safe to call again for the same reason
    /// they are: it reads the response and the corpus and writes what those two say, so running it
    /// twice writes the same row twice. A meeting rendered before anybody answered therefore reads
    /// as labels until something renders it again, and gains the name then — which is the honest
    /// reading of "from then on" when the name is a row a render looks up rather than a word
    /// written into the turns.
    /// </para>
    /// </remarks>
    public SpeakerAssignment? SettleTheMicrophone(
        Guid meetingId,
        SourceProfile profile,
        IEnumerable<SpeechSegment> segments)
    {
        if (Speakers.Resolve(profile, segments).Mine is not { } mine || Me() is not { } me)
        {
            return null;
        }

        return Assign(meetingId, mine, me, SpeakerAssignmentSource.Channel);
    }

    /// <summary>
    /// Somebody new. Never the user of this install: that flag moves through
    /// <see cref="ThisIsMe(Person)"/>, which is what keeps it on one person.
    /// </summary>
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

    /// <summary>
    /// Renames somebody and answers with the row it wrote, or nothing when this corpus no longer
    /// holds them. Every meeting that named them still does.
    /// </summary>
    /// <remarks>
    /// Why it finds its own row, and why it answers with nothing rather than throwing, is both
    /// <see cref="Rename(Node, string)"/>'s. What it does not do is refuse a name somebody else
    /// already carries: two people really are called the same thing, which is the whole reason a
    /// person is keyed on an id and drawn from a picker rather than typed.
    /// </remarks>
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

    /// <summary>
    /// Moves the flag naming the user of this install, taking it off whoever had it. There is one
    /// person behind the microphone, and two of them would leave <c>Speakers.Resolve</c> settling a
    /// voice onto whichever row a query happened to return first.
    /// </summary>
    /// <remarks>
    /// Not a unique index, and the reason is worth stating so nobody adds one and reverts this. The
    /// flag moving is one row losing it and another gaining it, and SQLite checks a unique index at
    /// the end of each statement rather than of the transaction — so the pair would be refused
    /// whenever the update setting it happened to run before the update clearing it, which is not
    /// something the caller can order. The invariant is real; this is the only place it can hold.
    /// </remarks>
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

    /// <summary>
    /// Forgets somebody nothing in this corpus names. Anything naming them is a refusal saying what,
    /// including the two the schema would only have set to null — a decision they made and an action
    /// they own — because those point at them exactly as a meeting does. Forgetting somebody this
    /// corpus no longer holds is not a failure.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why the refusal is in code while the cascade stays in the schema, why the counting and the
    /// delete are one transaction, and why nothing can report this refusal yet, is all
    /// <see cref="Remove(Node)"/>'s and is not said twice.
    /// </para>
    /// <para>
    /// <see cref="Person.IsMe"/> is not counted, and that is a decision rather than an oversight. It
    /// is a flag on the row and not something pointing at it: a corpus whose owner nothing else
    /// names is a fresh install, <see cref="Me"/> reads nobody, and the screen that asks who is
    /// using this install goes back to asking — which is the answer <see cref="Me"/>'s own remarks
    /// say repairs itself. Anything they were actually on is one of the six below and refuses.
    /// </para>
    /// </remarks>
    /// <exception cref="ClassificationException">Something names them, and the message says what.</exception>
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

    /// <summary>
    /// The pointers that are not zero, said in the order they were counted, and nothing at all about
    /// the ones that are. A refusal listing what is <em>not</em> in the way is one somebody has to
    /// read twice to find what is.
    /// </summary>
    private static string Pointing(params (int Count, string One, string Many)[] counted) =>
        string.Join(", ", counted
            .Where(kind => kind.Count > 0)
            .Select(kind => $"{kind.Count} {(kind.Count == 1 ? kind.One : kind.Many)}"));

    /// <summary>
    /// Puts somebody at an organization, open ended unless a start is given. Somebody can be at two
    /// at once; what they cannot be is at the same one twice without having left it, which is the
    /// same fact written down twice and is refused by the corpus.
    /// </summary>
    public Affiliation Join(Person person, Node organization, UtcTimestamp? from = null)
    {
        var affiliation = Affiliation.At(Guid.NewGuid(), person, organization, Now, from);
        context.Affiliations.Add(affiliation);
        context.SaveChanges();
        return affiliation;
    }

    /// <summary>
    /// Closes a spell rather than deleting it, so reading a meeting from back then still says who
    /// they worked for that day.
    /// </summary>
    public void Leave(Affiliation affiliation, UtcTimestamp at)
    {
        ArgumentNullException.ThrowIfNull(affiliation);

        affiliation.Ended(at);
        context.SaveChanges();
    }

    /// <summary>
    /// Names somebody on a meeting under one role. Both roles at once are two calls and two rows:
    /// somebody's own one to one is a meeting they attended and are the subject of.
    /// </summary>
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

    /// <summary>Takes one role off, leaving the other if the meeting names them under both.</summary>
    public void Unname(Guid meetingId, Person person, MeetingPersonRole role)
    {
        ArgumentNullException.ThrowIfNull(person);

        if (context.MeetingPeople.Find(meetingId, person.Id, role) is { } named)
        {
            context.MeetingPeople.Remove(named);
            context.SaveChanges();
        }
    }

    /// <summary>
    /// Settles a speaker label onto a person. The label stays exactly as the provider wrote it —
    /// this is what turns one into a name at render time, and it is the key a name hangs off, so
    /// the caller passes the label <c>SpeakerLabels.For</c> built and never a person's name.
    /// </summary>
    /// <param name="assignedBy">
    /// What settled it. <see cref="SpeakerAssignmentSource.Channel"/> is the recording having had
    /// nobody else it could be, and it never overwrites a person: somebody who said which voice is
    /// whose has answered a question the microphone was only guessing at. The other direction does
    /// overwrite, because that is a person correcting the guess.
    /// </param>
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

    /// <summary>Leaves the label unresolved again, which is what it was before somebody answered.</summary>
    public void Unassign(Guid meetingId, string speakerLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(speakerLabel);

        if (context.SpeakerAssignments.Find(meetingId, speakerLabel) is { } assignment)
        {
            context.SpeakerAssignments.Remove(assignment);
            context.SaveChanges();
        }
    }

    /// <summary>
    /// Takes off this meeting every assignment hanging off a label none of its turns carries, and
    /// answers how many went.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A label is a place in the audio, and an assignment hangs off one. A meeting transcribed
    /// again into a different set of labels leaves rows asserting that somebody spoke in a meeting
    /// where, as this corpus now reads it, they did not — <c>ISA.md</c> records that happening
    /// once, to the Python importer: every assignment matched no turn, no name reached the
    /// transcript, and nothing failed. Search already hides them behind an <c>EXISTS</c> over
    /// <c>utterances</c>, which is the reader's half; this is the writer's, and it is deliberately
    /// the same predicate inverted rather than a second way of deciding the same thing.
    /// </para>
    /// <para>
    /// <b>It is told a meeting and nothing else.</b> Handing it the labels would put the
    /// destructive decision in the caller — a set computed one row wrong deletes work nothing can
    /// put back, and an empty one takes every assignment the meeting has. Deriving it from the
    /// turns costs one subquery and leaves a caller no way to be wrong, which is worth more here
    /// than anywhere else in this type: these are the rows a person made by listening.
    /// </para>
    /// <para>
    /// So it reads the turns as they stand, and the caller's job is to call it once they are the
    /// meeting's: inside the swap's own transaction, after the new turns are saved, so a swap that
    /// rolls back takes this with it. The rows are only wrong once the new turns are the meeting's.
    /// </para>
    /// <para>
    /// It is here and not in the renderer for the reason the whole type exists: the human layer has
    /// one writer. A second place deleting these rows is how somebody's name ends up on another
    /// person's words, which is the invariant this file is on the audit floor for.
    /// </para>
    /// <para>
    /// <b>A stale row is what a meeting transcribed again into other labels leaves</b>, which
    /// <c>transcribe-again</c> now does. <see cref="Assign"/> has two callers —
    /// <see cref="SettleTheMicrophone"/>, which writes the label the render just produced, and
    /// <c>MeetingVoices.Save</c>, which writes a label a person named and refuses one no turn of
    /// the meeting carries — so every row this writes hangs off a label the meeting's turns carry
    /// when it is written. What takes that away is a second paid response with other labels, and
    /// this delete is what takes it: it is here ahead of it because a delete of the human layer is
    /// not something to invent under the pressure of a bug report.
    /// </para>
    /// <para>
    /// <b>A delete and not a refusal</b>, which is the opposite of what
    /// <c>MeetingRenderer.RefuseStrandedClaims</c> does with the other unrepeatable rows in that
    /// method — and the difference is what the row would mean afterwards. A claim citing a turn
    /// that is gone would point at nothing, so the corpus would lie about its own evidence and the
    /// render has to stop. A stale assignment is already wrong before this runs; taking it off is
    /// restoring what the corpus says, not losing what somebody did. The count comes back and no
    /// screen prints it: the prompt that transcribes again counts the names before and after and
    /// says how many came off.
    /// </para>
    /// <para>
    /// The one method here that does not save, because it stages nothing: the delete goes straight
    /// to the database, which is <c>MeetingRenderer.Forget</c>'s argument about the turns beside
    /// these rows. Rows this context had already read are detached, because a bulk statement leaves
    /// them describing rows that may be gone. Only <see cref="EntityState.Unchanged"/> ones: a
    /// staged insert is not in the database and the statement did not touch it, and a staged edit
    /// whose row the statement took comes back as a concurrency refusal, which is the loud answer
    /// and the one worth keeping.
    /// </para>
    /// </remarks>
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

    /// <summary>
    /// A word the transcription gets wrong and what it should say. Applied when rendering and never
    /// written into the raw response, which is what a citation is checked against.
    /// </summary>
    /// <param name="under">
    /// The node it applies inside, and everything below it. A jargon term belongs to the work it
    /// comes from rather than to one meeting of it.
    /// </param>
    /// <param name="meetingId">The one meeting it applies to. Neither scope makes it global.</param>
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

    /// <summary>Changes what a correction replaces the word with, and how it matches.</summary>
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

    /// <summary>
    /// Where an action stands and who took it. Keyed on the extraction and the action's position in
    /// it, never on an action's id, so what somebody marked is still on the right action after a
    /// rebuild has thrown every <c>action_items</c> row away and projected new ones.
    /// </summary>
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

    /// <summary>
    /// Puts one of a meeting's accepted summaries back as the one it shows. A person's word that
    /// nothing can produce again, which is why it is written here and nowhere else.
    /// </summary>
    /// <remarks>
    /// It stamps the one column and nothing else: the other runs, their rows and their files stay
    /// as they are, so putting a summary back is free and can be undone by putting another back.
    /// Which summary then shows is a question <c>CorpusSearch.TheRunThatCounts</c> answers from the
    /// later of <c>accepted_at</c> and <c>chosen_at</c>.
    /// </remarks>
    /// <exception cref="MeetingStageException">
    /// The meeting was never given that summary: no run of that id belongs to it, or it was never
    /// accepted. Nothing is written.
    /// </exception>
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

    /// <summary>
    /// The title and the note somebody wrote so a person who was not there can read the meeting.
    /// Nothing infers either, which is why they are stored beside the meeting and not projected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The recovery card is rewritten here because the title is on it, and this is the only place a
    /// title moves after the meeting was filed. Leaving it to <c>rebuild</c> was what the corpus did
    /// before, and a rename is not the moment anybody runs one: the folder would go on naming the
    /// meeting by a title nobody uses, and the day that mattered would be the day the database was
    /// gone and the card was the only thing left to read.
    /// </para>
    /// <para>
    /// The two halves are one transaction, which is the only arrangement that does not recreate the
    /// bug in a narrower window. The row is saved first because the card is produced from what the
    /// corpus holds — writing it first would put a title on disk that no statement had yet agreed
    /// to — but saved outside a transaction it would stand while a card write that could not
    /// happen threw, and a rename with a stale card is exactly what this method exists to prevent.
    /// Inside one, a disk that is full or a folder that cannot be written takes the rename back
    /// with it, and the person is told the title did not change rather than told nothing and left
    /// with a folder that disagrees.
    /// </para>
    /// <para>
    /// What the transaction cannot cover is the file itself, because a filesystem does not join a
    /// SQLite transaction: a rollback after the replace has happened leaves the new card beside the
    /// old row, which <see cref="Artifacts.ArtifactReconciler"/> reports as a hash that disagrees
    /// and <c>rebuild</c> puts right. That window is the one <see cref="Artifacts.DurableArtifact"/>
    /// already chooses everywhere — a file ahead of the corpus, never a corpus ahead of the file.
    /// </para>
    /// <para>
    /// Written on every call rather than only when the title actually moved. The card is a
    /// statement of what the corpus holds, not a diff of it, so a card that is missing, emptied or
    /// left behind by a write that never finished comes back on the next edit — and a comparison
    /// that decided otherwise would be one more thing that has to be right for the folder to be.
    /// The note is not on the card and never has been: five fields, and
    /// <see cref="MeetingManifest"/> says why.
    /// </para>
    /// </remarks>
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

    /// <summary>One instant, for as long as the edits made at it take.</summary>
    private sealed class Frozen(UtcTimestamp at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at.Value;
    }
}
