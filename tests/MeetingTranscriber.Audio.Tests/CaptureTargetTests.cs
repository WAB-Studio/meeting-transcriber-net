using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;

namespace MeetingTranscriber.Audio.Tests;

public class CaptureTargetTests
{
    [Fact]
    public void A_target_names_what_a_person_would_call_it()
    {
        new CaptureTarget.Program(new AudioProcess(1000, "msedge", 900)).Name.ShouldBe("msedge (pid 1000)");
        new CaptureTarget.Microphone(new AudioDevice("{id}", "Altavoces", true)).Name.ShouldBe("Altavoces");
        new CaptureTarget.WholeMachine().Name.ShouldBe("everything this machine plays");
    }

    [Fact]
    public void Channel_zero_follows_the_program_named_or_the_whole_machine()
    {
        var program = new AudioProcess(1000, "msedge", 900);

        CaptureTarget.Loopback(program).ShouldBe(new CaptureTarget.Program(program));
        CaptureTarget.Loopback(null).ShouldBeOfType<CaptureTarget.WholeMachine>();
    }
}
