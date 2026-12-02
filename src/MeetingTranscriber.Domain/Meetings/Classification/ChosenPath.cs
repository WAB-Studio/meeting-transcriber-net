namespace MeetingTranscriber.Domain.Meetings.Classification;

public sealed record ChosenPath(IReadOnlyList<Guid> Nodes)
{
    public static readonly ChosenPath Empty = new([]);

    public Guid? Deepest => Nodes.Count == 0 ? null : Nodes[^1];
}
