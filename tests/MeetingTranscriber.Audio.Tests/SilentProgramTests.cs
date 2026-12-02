using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public sealed class SilentProgramTests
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
}
