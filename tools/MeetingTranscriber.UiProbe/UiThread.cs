using System.Windows.Threading;

namespace MeetingTranscriber.UiProbe;

// The one STA thread every window is touched on. UI Automation is COM, so elements found on one
// apartment are not valid on another; running every call here also serialises the session, so
// McpHost needs no lock. Both hosts use it, so a finding reproduces under the same apartment.
internal sealed class UiThread : IDisposable
{
    // Long enough for the polite close and the kill inside it.
    internal static readonly TimeSpan ToStop = TimeSpan.FromSeconds(45);

    private readonly Dispatcher _dispatcher;

    private readonly Thread _thread;

    private UiThread(Dispatcher dispatcher, Thread thread)
    {
        _dispatcher = dispatcher;
        _thread = thread;
    }

    internal static UiThread Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();

        // Background: a wedged foreground thread would keep the process, and so the leash's job
        // handle, alive, leaving the application open.
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            Name = "ui-probe windows",
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return new UiThread(ready.Task.GetAwaiter().GetResult(), thread);
    }

    internal Task<T> RunAsync<T>(Func<T> work) => _dispatcher.InvokeAsync(work).Task;

    // False when the budget ran out; the caller is usually shutting the process down.
    internal bool RunWithin(TimeSpan budget, Action work) => _dispatcher.InvokeAsync(work).Task.Wait(budget);

    public void Dispose()
    {
        _dispatcher.InvokeShutdown();
        _thread.Join(ToStop);
    }
}
