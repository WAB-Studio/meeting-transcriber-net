using MeetingTranscriber.Domain.Meetings.Classification;

namespace MeetingTranscriber.Domain.Meetings.Shapes;

public sealed record ShapeOpens(
    int WorkOf,
    int Counterpart,
    int About,
    IReadOnlyList<PersonSlot> Somebody)
{
    public int Paths(MeetingNodeRole role) => role switch
    {
        MeetingNodeRole.WorkOf => WorkOf,
        MeetingNodeRole.Counterpart => Counterpart,
        MeetingNodeRole.About => About,
        _ => throw new InvalidOperationException($"A shape opens nothing for the role '{role}'."),
    };
}
