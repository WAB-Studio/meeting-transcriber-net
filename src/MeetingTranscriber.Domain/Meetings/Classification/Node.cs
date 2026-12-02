using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Domain.Meetings.Classification;

// Organization > Initiative > Topic. The nodes table's CHECKs hold the same rule.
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
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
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
        _ => null,
    };

    public static bool CanBeRoot(NodeKind kind) => Holds(kind) is not null;
}
