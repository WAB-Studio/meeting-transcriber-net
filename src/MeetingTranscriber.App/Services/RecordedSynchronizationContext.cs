namespace MeetingTranscriber.App.Services;

// What an async void or an async [RelayCommand] rethrows on the UI thread runs inside a
// DispatcherQueue callback, and WinUI fails fast on it without raising Application.UnhandledException
// (nor AppDomain's: the WinRT boundary caught it). So every callback posted to the UI thread writes
// what escapes it to the crash record first, then lets it go on and end the process as before.
public sealed class RecordedSynchronizationContext(SynchronizationContext inner, CrashRecord crashes) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) =>
        inner.Post(posted => crashes.Guard("SynchronizationContext.Post", () => d(posted)), state);

    public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);

    public override SynchronizationContext CreateCopy() => this;
}
