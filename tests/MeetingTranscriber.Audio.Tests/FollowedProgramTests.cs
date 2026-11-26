using System.Diagnostics;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public sealed class FollowedProgramTests
{
    [Fact]
    public void A_program_that_is_running_has_not_gone()
    {
        using var me = Process.GetCurrentProcess();
        using var watch = FollowedProgram.Open(new AudioProcess(me.Id, me.ProcessName, 0));

        watch.HasExited.ShouldBeFalse();
    }

    [Fact]
    public void A_program_that_ends_while_it_is_followed_has_gone()
    {
        using var program = AnotherProcess.Waiting();
        using var watch = FollowedProgram.Open(new AudioProcess(program.Id, "powershell", 0));

        try
        {
            watch.HasExited.ShouldBeFalse("the program was still running when it was first asked.");
        }
        finally
        {
            AnotherProcess.Kill(program);
        }

        SpinWait.SpinUntil(() => watch.HasExited, TimeSpan.FromSeconds(10)).ShouldBeTrue();
    }

    [Fact]
    public void A_root_that_exits_while_its_child_plays_has_not_gone()
    {
        using var program = AnotherProcess.Waiting();
        var child = new AudioProcess(program.Id + 1_000_000, "player", StartedBy: program.Id);
        using var watch = FollowedProgram.Open(
            new AudioProcess(program.Id, "powershell", 0), () => [child]);

        AnotherProcess.Kill(program);

        watch.HasExited.ShouldBeFalse("a child of the root is still running.");
    }

    [Fact]
    public void A_root_and_its_children_gone_has_gone()
    {
        using var program = AnotherProcess.Waiting();
        var unrelated = new AudioProcess(program.Id + 1_000_000, "other", StartedBy: 4);
        using var watch = FollowedProgram.Open(
            new AudioProcess(program.Id, "powershell", 0), () => [unrelated]);

        AnotherProcess.Kill(program);

        watch.HasExited.ShouldBeTrue();
    }

    [Fact]
    public void A_program_no_longer_running_when_it_is_followed_has_already_gone()
    {
        int id;
        using (var program = AnotherProcess.Waiting())
        {
            id = program.Id;
            AnotherProcess.Kill(program);
        }

        using var watch = FollowedProgram.Open(new AudioProcess(id, "powershell", 0));

        SpinWait.SpinUntil(() => watch.HasExited, TimeSpan.FromSeconds(10)).ShouldBeTrue();
    }

    [Fact]
    public void A_watch_let_go_of_answers_without_throwing()
    {
        using var me = Process.GetCurrentProcess();
        var watch = FollowedProgram.Open(new AudioProcess(me.Id, me.ProcessName, 0));

        watch.Dispose();
        watch.Dispose();

        watch.HasExited.ShouldBeFalse();
    }
}
