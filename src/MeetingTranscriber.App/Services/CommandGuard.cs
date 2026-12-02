namespace MeetingTranscriber.App.Services;

// What an async command throws, the toolkit rethrows on the UI thread, where WinUI ends the process
// without raising Application.UnhandledException. So every async command runs through here: what its
// screen did not expect is written to the crash record, a notification says so, and the app carries on.
public sealed class CommandGuard(CrashRecord crashes, INotificationService notifications, TimeProvider clock)
{
    public async Task RunAsync(Func<Task> command, string? failed = null)
    {
        try
        {
            await command();
        }
        catch (Exception unexpected)
        {
            crashes.Write("Async command", unexpected, clock.GetUtcNow());
            notifications.Error(failed ?? "Common_SomethingUnexpectedWentWrong".GetLocalized());
        }
    }
}
