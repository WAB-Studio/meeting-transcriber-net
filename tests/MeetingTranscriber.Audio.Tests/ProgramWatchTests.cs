using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Tests;

public sealed class ProgramWatchTests
{
    [Fact]
    public void A_channel_moved_onto_another_program_watches_that_one_and_not_the_one_before()
    {
        using var a = AnotherProcess.Waiting();
        using var b = AnotherProcess.Waiting();
        using var watch = new ProgramWatch();

        try
        {
            watch.Watch(new CaptureTarget.Program(new AudioProcess(a.Id, "powershell", 0)));
            watch.Watch(new CaptureTarget.Program(new AudioProcess(b.Id, "powershell", 0)));

            AnotherProcess.Kill(a);
            watch.HasExited.ShouldBeFalse();

            AnotherProcess.Kill(b);

            SpinWait.SpinUntil(() => watch.HasExited, TimeSpan.FromSeconds(10)).ShouldBeTrue();
        }
        finally
        {
            AnotherProcess.Kill(a);
            AnotherProcess.Kill(b);
        }
    }

    [Fact]
    public void A_channel_moved_onto_the_whole_machine_watches_nothing()
    {
        using var a = AnotherProcess.Waiting();
        using var watch = new ProgramWatch();

        try
        {
            watch.Watch(new CaptureTarget.Program(new AudioProcess(a.Id, "powershell", 0)));
            AnotherProcess.Kill(a);
            SpinWait.SpinUntil(() => watch.HasExited, TimeSpan.FromSeconds(10)).ShouldBeTrue();

            watch.Watch(new CaptureTarget.WholeMachine());

            watch.HasExited.ShouldBeFalse();
        }
        finally
        {
            AnotherProcess.Kill(a);
        }
    }
}
