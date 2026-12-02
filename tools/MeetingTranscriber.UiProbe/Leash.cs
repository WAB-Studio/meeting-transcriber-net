using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MeetingTranscriber.UiProbe;

// A job object with KILL_ON_JOB_CLOSE, so the kernel ends the application when this process dies
// however it dies (killed, client gone). A backstop: the polite close in LaunchedApp.Dispose runs
// first so the application can finish writing.
internal sealed class Leash : IDisposable
{
    private IntPtr _job;

    private Leash(IntPtr job) => _job = job;

    // Never throws: without a leash the probe still works, and `warning` says what is at risk.
    internal static Leash? Attach(Process application, out string? warning)
    {
        warning = null;

        var job = Native.CreateJobObject(IntPtr.Zero, null);
        if (job != IntPtr.Zero)
        {
            var limits = default(Native.JobExtendedLimits);
            limits.BasicLimitInformation.LimitFlags = Native.JobLimitKillOnJobClose;

            if (Native.SetInformationJobObject(
                    job, Native.JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<Native.JobExtendedLimits>())
                && Native.AssignProcessToJobObject(job, application.Handle))
            {
                return new Leash(job);
            }

            Native.CloseHandle(job);
        }

        warning =
            $"Windows would not put process {application.Id} in a job object, so if this process is killed "
            + "rather than asked to stop, the application it started will be left open. Close it by hand if that happens.";
        return null;
    }

    // Closing the handle kills what is left in the job.
    public void Dispose()
    {
        if (_job != IntPtr.Zero)
        {
            Native.CloseHandle(_job);
            _job = IntPtr.Zero;
        }
    }
}
