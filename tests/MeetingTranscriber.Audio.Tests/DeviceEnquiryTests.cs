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

    [Fact]
    public void A_question_that_has_not_come_back_is_not_put_to_the_machine_again()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);

        try
        {
            Should.Throw<AudioDeviceWedgedException>(() =>
                DeviceEnquiry.Answering(DeviceQuestion.Microphones, Wedging(stuck)));

            var asked = false;
            var clock = Stopwatch.StartNew();

            var refused = Should.Throw<AudioDeviceWedgedException>(() => DeviceEnquiry.Answering(
                DeviceQuestion.Microphones,
                () =>
                {
                    asked = true;
                    return new object();
                }));

            clock.Elapsed.ShouldNotHaveSpentTheDeadline();
            asked.ShouldBeFalse();
            refused.Message.ShouldContain(DeviceQuestion.Microphones.Asked);
        }
        finally
        {
            TheMachineComesBack(stuck, DeviceQuestion.Microphones);
        }
    }

    [Fact]
    public void A_question_still_out_there_leaves_a_different_one_asked()
    {
        using var stuck = new ManualResetEventSlim(initialState: false);

        try
        {
            Should.Throw<AudioDeviceWedgedException>(() =>
                DeviceEnquiry.Answering(DeviceQuestion.PlaybackDevice, Wedging(stuck)));

            var listed = false;

            Deadlines.Time(() =>
                    DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => listed = true).ShouldBeTrue())
                .ShouldNotHaveSpentTheDeadline();

            listed.ShouldBeTrue();

            Should.Throw<AudioDeviceWedgedException>(() =>
                DeviceEnquiry.Answering(DeviceQuestion.PlaybackDevice, () => new object()));
        }
        finally
        {
            TheMachineComesBack(stuck, DeviceQuestion.PlaybackDevice);
        }
    }

    [Fact]
    public void Two_lookers_that_arrive_together_pay_the_deadline_once_each_and_no_more()
    {
        using var stuckFirst = new ManualResetEventSlim(initialState: false);
        using var stuckSecond = new ManualResetEventSlim(initialState: false);
        using var secondCameBack = new ManualResetEventSlim(initialState: false);
        var secondWaited = TimeSpan.Zero;
        Exception? secondMet = null;

        try
        {
            var second = new Thread(() =>
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
                secondWaited = Deadlines.Time(() => secondMet = Record.Exception(() =>
                {
                    DeviceEnquiry.Answering(
                        DeviceQuestion.PlaybackDevice,
                        Wedging(stuckSecond, cameBack: secondCameBack));
                }));
            })
            {
                IsBackground = true,
                Name = "the screen looking",
            };

            second.Start();

            Deadlines.Time(() => Should.Throw<AudioDeviceWedgedException>(() =>
                    DeviceEnquiry.Answering(DeviceQuestion.Microphones, Wedging(stuckFirst))))
                .ShouldHaveWaitedTheDeadline();

            second.Join();
            secondMet.ShouldBeOfType<AudioDeviceWedgedException>();
            secondWaited.ShouldHaveWaitedTheDeadline();

            var asked = false;
            Deadlines.Time(() => Should.Throw<AudioDeviceWedgedException>(() =>
                    DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => asked = true)))
                .ShouldNotHaveSpentTheDeadline();
            asked.ShouldBeFalse();

            stuckSecond.Set();
            secondCameBack.Wait(Deadlines.Patience, TestContext.Current.CancellationToken)
                .ShouldBeTrue();

            Deadlines.Time(() => Should.Throw<AudioDeviceWedgedException>(() =>
                    DeviceEnquiry.Answering(DeviceQuestion.Microphones, () => asked = true)))
                .ShouldNotHaveSpentTheDeadline();
            asked.ShouldBeFalse();

            DeviceEnquiry.Answering(DeviceQuestion.PlaybackDevice, () => true).ShouldBeTrue();
        }
        finally
        {
            stuckSecond.Set();
            TheMachineComesBack(stuckFirst, DeviceQuestion.Microphones);
        }
    }

    [Fact]
    public void Both_questions_this_application_asks_about_devices_go_through_the_deadline()
    {
        ItsOwnCallerIsRefused(DeviceQuestion.Microphones, () => AudioDevices.Microphones());
        ItsOwnCallerIsRefused(DeviceQuestion.PlaybackDevice, () => AudioDevices.DefaultPlayback());
    }

    private static void ItsOwnCallerIsRefused(DeviceQuestion question, Action caller)
    {
        using var stuck = new ManualResetEventSlim(initialState: false);

        try
        {
            Should.Throw<AudioDeviceWedgedException>(() =>
                DeviceEnquiry.Answering(question, Wedging(stuck)));

            Deadlines.Time(() => Should.Throw<AudioDeviceWedgedException>(caller))
                .ShouldNotHaveSpentTheDeadline();
        }
        finally
        {
            TheMachineComesBack(stuck, question);
        }
    }

    private static Func<object> Wedging(ManualResetEventSlim stuck, ManualResetEventSlim? cameBack = null) =>
        () =>
        {
            stuck.Wait(Timeout.Infinite);
            cameBack?.Set();
            return new object();
        };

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
