using CommunityToolkit.Mvvm.Messaging.Messages;

using MeetingTranscriber.Domain.Meetings;

namespace MeetingTranscriber.App.Messages;

public sealed class WhoIsThisRequest(OpenedOver openedOver, IReadOnlyList<Node> organizations, Person? correcting)
    : AsyncRequestMessage<Guid?>
{
    public OpenedOver OpenedOver { get; } = openedOver;

    public IReadOnlyList<Node> Organizations { get; } = organizations;

    public Person? Correcting { get; } = correcting;
}
