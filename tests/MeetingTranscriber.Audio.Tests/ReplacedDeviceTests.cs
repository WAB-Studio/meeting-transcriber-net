using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Tests;

public class ReplacedDeviceTests
{
    private static readonly AudioDevice Jabra = new("{0.0.1.0}.jabra", "Jabra Evolve 65", false);
    private static readonly AudioDevice Realtek = new("{0.0.1.0}.realtek", "Realtek Array", true);

    [Theory]
    [MemberData(nameof(WhatEndedAndWhetherItIsFollowed))]
    public void Only_a_microphone_that_went_away_is_followed(
        CaptureTarget listening, bool ended, bool followed)
    {
        ReplacedDevice.IsFollowed(listening, ended).ShouldBe(followed);
    }

    [Fact]
    public void The_same_device_is_not_opened_again_after_a_move_that_brought_nothing()
    {
        ReplacedDevice.IsWorthTrying(Jabra, Jabra.Id, broughtNothing: true).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(WhatIsWorthTrying))]
    public void A_device_is_worth_opening_unless_opening_it_already_brought_nothing(
        string? lastTried, bool broughtNothing, bool worth)
    {
        ReplacedDevice.IsWorthTrying(Jabra, lastTried, broughtNothing).ShouldBe(worth);
    }

    public static TheoryData<CaptureTarget, bool, bool> WhatEndedAndWhetherItIsFollowed() =>
        new()
        {
            { new CaptureTarget.Microphone(Jabra), true, true },
            { new CaptureTarget.Microphone(Jabra), false, false },
            { new CaptureTarget.Program(new AudioProcess(8124, "teams", StartedBy: 1084)), true, false },
            { new CaptureTarget.WholeMachine(), true, false },
        };

    public static TheoryData<string?, bool, bool> WhatIsWorthTrying() =>
        new()
        {
            { null, false, true },

            { Jabra.Id, false, true },

            { Realtek.Id, true, true },
        };
}
