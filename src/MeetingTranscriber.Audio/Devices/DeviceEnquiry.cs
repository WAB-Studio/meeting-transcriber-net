namespace MeetingTranscriber.Audio.Devices;

// Asks the audio stack a question within the deadline. A question given up on is refused at once
// until its abandoned thread comes back: a fresh ask would only wedge beside it, and a burst of
// device events would otherwise pile threads into a stuck audio service.
public static class DeviceEnquiry
{
    private static readonly List<Outstanding> GivenUpOn = [];

    public static T Answering<T>(DeviceQuestion question, Func<T> ask)
    {
        lock (GivenUpOn)
        {
            GivenUpOn.RemoveAll(outstanding => outstanding.Answered);
            if (GivenUpOn.Exists(outstanding => outstanding.About == question))
            {
                throw AudioDeviceWedgedException.NoAnswerAbout(question.Asked);
            }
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
            lock (GivenUpOn)
            {
                GivenUpOn.Add(mine);
            }

            throw;
        }
    }

    private sealed class Outstanding(DeviceQuestion about)
    {
        internal volatile bool Answered;

        internal DeviceQuestion About => about;
    }
}
