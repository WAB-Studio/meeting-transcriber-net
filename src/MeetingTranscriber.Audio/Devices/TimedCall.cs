using System.Runtime.ExceptionServices;

using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Devices;

// Runs a synchronous driver call on a thread of its own and stops waiting at the deadline. A
// dedicated thread rather than the pool: one that never comes back must not starve anything.
internal static class TimedCall
{
    internal static T Answering<T>(string named, Func<T> ask, Func<AudioDeviceWedgedException> gaveUp)
    {
        T? asked = default;
        Exception? refused = null;

        var thread = new Thread(() =>
        {
            try
            {
                asked = ask();
            }
            catch (Exception no)
            {
                refused = no;
            }
        })
        {
            IsBackground = true,
            Name = named,
        };

        thread.Start();

        if (!thread.Join(CaptureLoop.StopsWithin))
        {
            throw gaveUp();
        }

        if (refused is not null)
        {
            ExceptionDispatchInfo.Capture(refused).Throw();
        }

        return asked!;
    }
}
