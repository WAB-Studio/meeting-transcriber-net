using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Testing;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;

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

    [Fact]
    public void A_microphone_is_never_handed_to_channel_zeros_watch()
    {
        using var watch = new ProgramWatch();

        Should.Throw<AudioContractException>(() =>
            watch.Watch(new CaptureTarget.Microphone(new AudioDevice("{id}", "Micrófono", true))));
    }

    [Fact]
    public void Channel_zeros_watch_is_handed_over_where_the_channel_moves_and_nowhere_else()
    {
        var code = SourceText.WithoutProse(
            RepositoryTree.At("src/MeetingTranscriber.Audio/CaptureSession.cs"));

        code.ShouldNotContain("FollowedProgram.Watching");
        code.Split("channelZero.Watch(").Length.ShouldBe(3, "once in Opening and once in Move.");
        BodyOf(code, "private static CaptureSession Opening(").ShouldContain("channelZero.Watch(");
        BodyOf(code, "private void Move(").ShouldContain("channelZero.Watch(");
    }

    private static string BodyOf(string code, string signature)
    {
        var start = code.IndexOf(signature, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, $"{signature} is not in CaptureSession.cs.");
        var body = code[start..];
        var end = body.IndexOf("\n    private ", 1, StringComparison.Ordinal);
        return end < 0 ? body : body[..end];
    }
}
