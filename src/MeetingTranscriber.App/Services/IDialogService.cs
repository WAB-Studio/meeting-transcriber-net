
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;

namespace MeetingTranscriber.App.Services;

public interface IDialogService
{
    bool IsShowing { get; }

    Task<bool> ConfirmAsync(string title, string says, string confirm, string cancel);

    Task<Guid?> AskWhoAsync(PersonLookupContext openedOver, IReadOnlyList<Node> organizations, Person? correcting);
}
