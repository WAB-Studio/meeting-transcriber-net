using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Testing;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public sealed partial class SilentProgramTests
{
    private static readonly CaptureTarget Program =
        new CaptureTarget.Program(new AudioProcess(8124, "teams", StartedBy: 1084));

    private static readonly CaptureTarget WholeMachine = new CaptureTarget.WholeMachine();

    private static readonly LevelReading Nothing = new(0f);

    [Fact]
    public void A_program_that_has_played_nothing_at_all_for_long_enough_says_so()
    {
        SilentProgram.IsSilent(Program, Nothing, SilentProgram.Waits).ShouldBeTrue();
        SilentProgram.IsSilent(Program, Nothing, SilentProgram.Waits + Duration.FromSeconds(600))
            .ShouldBeTrue();
    }

    [Fact]
    public void A_program_that_has_only_just_opened_says_nothing_yet()
    {
        SilentProgram.IsSilent(Program, Nothing, Duration.Zero).ShouldBeFalse();
        SilentProgram.IsSilent(Program, Nothing, SilentProgram.Waits - Duration.FromMilliseconds(1))
            .ShouldBeFalse();
    }

    [Fact]
    public void A_program_that_has_ever_made_a_sound_is_the_right_program()
    {
        SilentProgram.IsSilent(Program, new LevelReading(0.0001f), Duration.FromSeconds(3600))
            .ShouldBeFalse();
    }

    [Fact]
    public void A_channel_recording_the_whole_machine_is_never_the_wrong_program()
    {
        SilentProgram.IsSilent(WholeMachine, Nothing, Duration.FromSeconds(3600)).ShouldBeFalse();
    }

    [Fact]
    public void A_move_starts_the_silence_over()
    {
        var body = TheBodyOfListenTo().Match(SourceText.WithoutProse(TheSource()));

        body.Success.ShouldBeTrue(
            "CaptureSource.Switch is not where this reads for any more, and a guard that cannot "
            + "find the method passes over anything.");

        var handover = body.Value.IndexOf("Volatile.Write(ref stream, next)", StringComparison.Ordinal);
        var meter = body.Value.IndexOf("Volatile.Write(ref delivered, new SourceMeter())", StringComparison.Ordinal);
        var clock = body.Value.IndexOf("Volatile.Write(ref listeningSince,", StringComparison.Ordinal);

        handover.ShouldBeGreaterThan(-1, "the line the channel moves on has gone from Switch");
        meter.ShouldBeGreaterThan(-1, "a move no longer empties what the device delivered");
        clock.ShouldBeGreaterThan(-1, "a move no longer restarts the ten seconds");
        meter.ShouldBeLessThan(handover, "the delivered meter is emptied after the handover");
        clock.ShouldBeLessThan(handover, "the clock is restarted after the handover");
    }

    [GeneratedRegex(
        @"internal void Switch\([\s\S]*?(?=\n\s*(?:\[|(?:public|internal|private|protected)\s))")]
    private static partial Regex TheBodyOfListenTo();

    private static FileInfo TheSource() =>
        RepositoryTree.At("src/MeetingTranscriber.Audio/CaptureSource.cs");
}
