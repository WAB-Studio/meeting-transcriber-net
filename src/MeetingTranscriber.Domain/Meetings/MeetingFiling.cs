namespace MeetingTranscriber.Domain.Meetings;

public sealed record ChosenPath(IReadOnlyList<Guid> Nodes)
{
    public static readonly ChosenPath Empty = new([]);

    public Guid? Deepest => Nodes.Count == 0 ? null : Nodes[^1];
}

public sealed record ChosenPerson(Guid? PersonId, bool Attended, bool Subject)
{
    public static readonly ChosenPerson NobodyYet = new(null, Attended: true, Subject: false);

    public bool Carries(MeetingPersonRole role) => role switch
    {
        MeetingPersonRole.Attended => Attended,
        MeetingPersonRole.Subject => Subject,
        _ => throw new InvalidOperationException($"A place for somebody has no answer for '{role}'."),
    };

    public ChosenPerson Flipped(MeetingPersonRole role) => role switch
    {
        MeetingPersonRole.Attended => this with { Attended = !Attended },
        MeetingPersonRole.Subject => this with { Subject = !Subject },
        _ => throw new InvalidOperationException($"A place for somebody has no answer for '{role}'."),
    };
}

public sealed record MeetingFiling(
    MeetingShape? Shape,
    IReadOnlyList<ChosenPath> WorkOf,
    IReadOnlyList<ChosenPath> Counterpart,
    IReadOnlyList<ChosenPath> About,
    IReadOnlyList<ChosenPerson> Somebody)
{
    public static readonly MeetingFiling Nothing = new(null, [], [], [], []);

    public MeetingFiling ShapedBy(MeetingShape shape)
    {
        var opens = MeetingShapes.Opens(shape);
        var somebody = Somebody.Where(slot => slot.PersonId is not null).ToArray();

        return new MeetingFiling(
            shape,
            Beside(WorkOf, opens.WorkOf),
            Beside(Counterpart, opens.Counterpart),
            Beside(About, opens.About),
            [
                .. somebody,
                .. opens.Somebody
                    .Skip(somebody.Length)
                    .Select(slot => new ChosenPerson(null, slot.Attended, slot.Subject)),
            ]);
    }

    public MeetingFiling FilledFrom(MeetingFiling kept)
    {
        ArgumentNullException.ThrowIfNull(kept);

        var keptSlots = kept.Somebody.Where(slot => slot.PersonId is not null).ToArray();
        var standing = Somebody
            .Where(slot => slot.PersonId is not null)
            .Select(slot => slot.Attended || slot.Subject
                ? slot
                : keptSlots.FirstOrDefault(
                    held => held.PersonId == slot.PersonId && (held.Attended || held.Subject)) ?? slot)
            .ToArray();
        var already = standing.Select(slot => slot.PersonId).ToHashSet();

        return new MeetingFiling(
            null,
            Adding(WorkOf, kept.WorkOf),
            Adding(Counterpart, kept.Counterpart),
            Adding(About, kept.About),
            [
                .. standing,
                .. keptSlots.Where(slot => already.Add(slot.PersonId)),
            ]);
    }

    public IReadOnlyList<ChosenPath> Column(MeetingNodeRole role) => role switch
    {
        MeetingNodeRole.WorkOf => WorkOf,
        MeetingNodeRole.Counterpart => Counterpart,
        MeetingNodeRole.About => About,
        _ => throw new InvalidOperationException($"A filing has no column for the role '{role}'."),
    };

    public MeetingFiling With(MeetingNodeRole column, IReadOnlyList<ChosenPath> paths) => column switch
    {
        MeetingNodeRole.WorkOf => this with { WorkOf = paths },
        MeetingNodeRole.Counterpart => this with { Counterpart = paths },
        MeetingNodeRole.About => this with { About = paths },
        _ => throw new InvalidOperationException($"A filing has no column for the role '{column}'."),
    };

    public IReadOnlyList<(Guid Node, MeetingNodeRole Role)> Links =>
    [
        .. Enum.GetValues<MeetingNodeRole>()
            .SelectMany(role => Column(role)
                .Select(path => path.Deepest)
                .Where(node => node is not null)
                .Select(node => (Node: node!.Value, Role: role)))
            .Distinct(),
    ];

    public IReadOnlyList<(Guid Person, MeetingPersonRole Role)> Named =>
    [
        .. Somebody
            .Where(slot => slot.PersonId is not null)
            .SelectMany(slot => Enum.GetValues<MeetingPersonRole>()
                .Where(slot.Carries)
                .Select(role => (Person: slot.PersonId!.Value, Role: role)))
            .Distinct(),
    ];

    private static IReadOnlyList<ChosenPath> Adding(IReadOnlyList<ChosenPath> answered, IReadOnlyList<ChosenPath> kept)
    {
        var filled = answered.Where(path => path.Deepest is not null).ToList();
        var deepest = filled.Select(path => path.Deepest).ToHashSet();

        filled.AddRange(kept.Where(path => path.Deepest is not null && deepest.Add(path.Deepest)));

        return filled;
    }

    private static IReadOnlyList<ChosenPath> Beside(IReadOnlyList<ChosenPath> answered, int howMany)
    {
        var filled = answered.Where(path => path.Deepest is not null).ToArray();

        return [.. filled, .. Enumerable.Repeat(ChosenPath.Empty, Math.Max(0, howMany - filled.Length))];
    }
}
