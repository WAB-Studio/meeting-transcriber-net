using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings;

public enum NodeKind
{
    Organization = 1,

    Initiative = 2,

    Topic = 3,
}

public enum MeetingNodeRole
{
    WorkOf = 1,

    Counterpart = 2,

    About = 3,
}

public enum MeetingPersonRole
{
    Attended = 1,

    Subject = 2,
}

public class Node
{
    public const int MaxDepth = 2;

    private Node(string name) => Name = name;

    public Guid Id { get; private set; }

    public Guid? ParentId { get; private set; }

    public NodeKind Kind { get; private set; }

    public string Name { get; set; }

    public int Depth { get; private set; }

    public NodeKind? ParentKind { get; private set; }

    public int? ParentDepth { get; private set; }

    public UtcTimestamp CreatedAt { get; private set; }

    public UtcTimestamp UpdatedAt { get; set; }

    public static Node Root(Guid id, NodeKind kind, string name, UtcTimestamp now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!CanBeRoot(kind))
        {
            throw new ClassificationException(
                $"'{name}' is a {kind} and cannot be a root; it belongs inside an {NodeKind.Initiative}.");
        }

        return new Node(name)
        {
            Id = id,
            Kind = kind,
            Depth = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static Node Under(Guid id, Node parent, NodeKind kind, string name, UtcTimestamp now)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (Holds(parent.Kind) != kind)
        {
            throw new ClassificationException(
                $"A {parent.Kind} holds {Holds(parent.Kind)?.ToString() ?? "nothing"}, so '{name}' cannot be a {kind} inside it.");
        }

        if (parent.Depth + 1 > MaxDepth)
        {
            throw new ClassificationException(
                $"'{name}' would sit at depth {parent.Depth + 1}, and the tree stops at {MaxDepth}.");
        }

        return new Node(name)
        {
            Id = id,
            ParentId = parent.Id,
            Kind = kind,
            Depth = parent.Depth + 1,
            ParentKind = parent.Kind,
            ParentDepth = parent.Depth,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public static NodeKind? Holds(NodeKind kind) => kind switch
    {
        NodeKind.Organization => NodeKind.Initiative,
        NodeKind.Initiative => NodeKind.Topic,
        NodeKind.Topic => null,

        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown node kind."),
    };

    public static bool CanBeRoot(NodeKind kind) => Holds(kind) is not null;
}

public class MeetingNode
{
    public Guid MeetingId { get; set; }

    public Guid NodeId { get; set; }

    public MeetingNodeRole Role { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}

public class MeetingTemplate
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public UtcTimestamp CreatedAt { get; set; }
}

public class TemplateNode
{
    public Guid TemplateId { get; set; }

    public Guid NodeId { get; set; }

    public MeetingNodeRole Role { get; set; }
}

public class TemplatePerson
{
    public Guid TemplateId { get; set; }

    public Guid PersonId { get; set; }

    public MeetingPersonRole Role { get; set; }
}
