
using MeetingTranscriber.Domain.Meetings.People;

namespace MeetingTranscriber.App.Services;

public interface IDialogService
{
    bool IsShowing { get; }

    Task<bool> ConfirmAsync(string title, string says, string confirm, string cancel);

    Task<Guid?> AskWhoAsync(PersonLookupContext openedOver, Person? correcting);

    Task ChooseLabelsAsync(LabelPickerViewModel picker);

    Task<LabelPlace?> ChooseWhereAsync(Guid label);
}
