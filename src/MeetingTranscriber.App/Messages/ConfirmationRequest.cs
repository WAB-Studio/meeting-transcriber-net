using CommunityToolkit.Mvvm.Messaging.Messages;

namespace MeetingTranscriber.App.Messages;

public sealed class ConfirmationRequest(string title, string says, string confirm, string cancel) : AsyncRequestMessage<bool>
{
    public string Title { get; } = title;

    public string Says { get; } = says;

    public string Confirm { get; } = confirm;

    public string Cancel { get; } = cancel;
}
