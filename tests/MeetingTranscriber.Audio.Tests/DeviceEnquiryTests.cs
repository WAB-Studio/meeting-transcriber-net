using System.Diagnostics;
using System.Runtime.InteropServices;

using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Tests;

public class DeviceEnquiryTests
{
    [Fact]
    public void A_machine_that_never_says_what_it_has_is_given_up_on_rather_than_waited_on()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);
        var listed = false;

        try
        {
            var clock = Stopwatch.StartNew();

            var wedged = Should.Throw<AudioDeviceWedgedException>(() => DeviceEnquiry.Answering(
                DeviceQuestion.Microphones,
                () =>
                {
                    stuck.Wait(Timeout.Infinite);
                    listed = true;
                    return new object();
                }));

            clock.Elapsed.ShouldHaveWaitedTheDeadline();

            listed.ShouldBeFalse();
            wedged.Message.ShouldContain(DeviceQuestion.Microphones.Asked);
        }
        finally
        {
            TheMachineComesBack(stuck, DeviceQuestion.Microphones);
        }
    }

    [Fact]
    public void A_machine_that_answers_hands_back_what_it_said_and_no_deadline_is_spent()
    {
        var devices = new object();
        object? listed = null;

        Deadlines.Time(() => listed = DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => devices))
            .ShouldNotHaveSpentTheDeadline();

        listed.ShouldBeSameAs(devices);
    }

    [Fact]
    public void A_machine_that_refuses_says_so_in_its_own_words_and_at_once()
    {
        var refusal = new COMException("the audio service is not running");
        var clock = Stopwatch.StartNew();

        var thrown = Should.Throw<COMException>(() =>
            DeviceEnquiry.Answering<object>(DeviceQuestion.Microphones, () => throw refusal));

        clock.Elapsed.ShouldNotHaveSpentTheDeadline();
        thrown.ShouldBeSameAs(refusal);

        DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => true).ShouldBeTrue();
    }

    private static void TheMachineComesBack(ManualResetEventSlim stuck, DeviceQuestion question)
    {
        stuck.Set();

        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Deadlines.Patience)
        {
            try
            {
                DeviceEnquiry.Answering(question, () => true).ShouldBeTrue();
                return;
            }
            catch (AudioDeviceWedgedException)
            {
                Thread.Sleep(millisecondsTimeout: 1);
            }
        }

        DeviceEnquiry.Answering(question, () => true).ShouldBeTrue();
    }
}
