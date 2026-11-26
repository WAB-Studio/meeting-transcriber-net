namespace MeetingTranscriber.Audio.Tests;

public class ReopenedSourceTests
{
    private static readonly AudioDevice Jabra = new("{0.0.1.0}.jabra", "Jabra Evolve 65", false);

    private static readonly AudioProcess Teams = new(8124, "teams", StartedBy: 1084);

    private static FramePositions Carried() => new(48_000);

    [Theory]
    [MemberData(nameof(WhatCarriesTheSequenceOn))]
    public void Both_ways_of_obtaining_channel_zero_carry_the_sequence_on_and_a_microphone_does_not(CaptureTarget listening, bool carries)
    {
        ReopenedSource.CarriesTheSequenceOn(listening).ShouldBe(carries);
    }

    [Fact]
    public void A_microphone_refuses_a_sequence_because_it_numbers_its_own_frames()
    {
        var refused = Should.Throw<AudioCaptureException>(
            () => ReopenedSource.EnsureMayCarryOn(new CaptureTarget.Endpoint(Jabra), Carried()));

        refused.Message.ShouldContain("Jabra Evolve 65");
        refused.Message.ShouldContain("numbers its own frames");
    }

    [Fact]
    public void A_program_takes_a_sequence_without_objecting()
    {
        Should.NotThrow(
            () => ReopenedSource.EnsureMayCarryOn(new CaptureTarget.Program(Teams), Carried()));
    }

    [Fact]
    public void The_whole_machines_audio_takes_a_sequence_without_objecting()
    {
        Should.NotThrow(
            () => ReopenedSource.EnsureMayCarryOn(new CaptureTarget.TheWholeMachine(), Carried()));
    }

    [Theory]
    [MemberData(nameof(EveryShape))]
    public void Nothing_is_refused_when_no_sequence_is_being_carried_on(CaptureTarget listening)
    {
        Should.NotThrow(() => ReopenedSource.EnsureMayCarryOn(listening, carryingOn: null));
    }

    public static TheoryData<CaptureTarget, bool> WhatCarriesTheSequenceOn() =>
        new()
        {
            { new CaptureTarget.Endpoint(Jabra), false },
            { new CaptureTarget.Program(Teams), true },
            { new CaptureTarget.TheWholeMachine(), true },
        };

    public static TheoryData<CaptureTarget> EveryShape() =>
        new()
        {
            new CaptureTarget.Endpoint(Jabra),
            new CaptureTarget.Program(Teams),
            new CaptureTarget.TheWholeMachine(),
        };
}
