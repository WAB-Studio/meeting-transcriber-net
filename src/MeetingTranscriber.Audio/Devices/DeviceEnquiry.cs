namespace MeetingTranscriber.Audio.Devices;

public static class DeviceEnquiry
{
    private static readonly List<Outstanding> GivenUpOn = [];

    public static T Answering<T>(DeviceQuestion question, Func<T> ask)
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(ask);

        if (StillOutThere(question))
        {
            throw AudioDeviceWedgedException.NoAnswerAbout(question.Asked);
        }

        var mine = new Outstanding(question);

        try
        {
            return TimedCall.Answering(
                question.Asked,
                () =>
                {
                    try
                    {
                        return ask();
                    }
                    finally
                    {
                        mine.Answered = true;
                    }
                },
                () => AudioDeviceWedgedException.NoAnswerAbout(question.Asked));
        }
        catch (AudioDeviceWedgedException)
        {
            Remember(mine);
            throw;
        }
    }

    private static bool StillOutThere(DeviceQuestion question)
    {
        lock (GivenUpOn)
        {
            GivenUpOn.RemoveAll(outstanding => outstanding.Answered);
            return GivenUpOn.Exists(outstanding => outstanding.About == question);
        }
    }

    private static void Remember(Outstanding outstanding)
    {
        lock (GivenUpOn)
        {
            GivenUpOn.Add(outstanding);
        }
    }

    private sealed class Outstanding(DeviceQuestion about)
    {
        private volatile bool answered;

        internal DeviceQuestion About => about;

        internal bool Answered
        {
            get => answered;
            set => answered = value;
        }
    }
}
