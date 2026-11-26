using System.Runtime.ExceptionServices;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Devices;

internal static class TimedCall
{
    internal static T Answering<T>(string named, Func<T> ask, Func<AudioDeviceWedgedException> gaveUp)
    {
        var gate = new object();
        var answered = false;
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

            Volatile.Write(ref answered, true);

            lock (gate)
            {
                Monitor.PulseAll(gate);
            }
        })
        {
            IsBackground = true,
            Name = named,
        };

        thread.Start();

        lock (gate)
        {
            if (!Volatile.Read(ref answered))
            {
                Monitor.Wait(gate, CaptureLoop.StopsWithin);
            }

            if (!Volatile.Read(ref answered))
            {
                throw gaveUp();
            }
        }

        if (refused is not null)
        {
            ExceptionDispatchInfo.Capture(refused).Throw();
        }

        return asked!;
    }
}
