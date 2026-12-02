using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public class AudioProcessesTests
{
    private const int Shell = 900;

    private static readonly AudioProcess Browser = new(1000, "msedge", Shell);
    private static readonly AudioProcess Renderer = new(1001, "msedge", Browser.Id);
    private static readonly AudioProcess Audio = new(1002, "msedge", Browser.Id);
    private static readonly AudioProcess Teams = new(2000, "ms-teams", Shell);

    [Fact]
    public void A_process_id_finds_its_program()
    {
        AudioProcesses.Choose([Browser, Renderer, Teams], "1001").ShouldBe(Renderer);
    }

    [Fact]
    public void A_process_id_nothing_is_running_as_says_so()
    {
        Should.Throw<AudioCaptureException>(() => AudioProcesses.Choose([Browser, Teams], "4242"))
            .Message.ShouldContain("4242");
    }

    [Fact]
    public void A_whole_name_finds_its_program()
    {
        AudioProcesses.Choose([Browser, Teams], "ms-teams").ShouldBe(Teams);
    }

    [Fact]
    public void The_part_of_a_name_somebody_types_finds_its_program()
    {
        AudioProcesses.Choose([Browser, Teams], "teams").ShouldBe(Teams);
    }

    [Fact]
    public void A_name_that_is_a_whole_tree_finds_the_process_that_started_it()
    {
        AudioProcesses.Choose([Renderer, Audio, Browser], "msedge").ShouldBe(Browser);
    }

    [Fact]
    public void A_name_reappearing_under_a_helper_is_still_one_tree()
    {
        var helper = new AudioProcess(1010, "msedgewebview2", Browser.Id);
        var again = new AudioProcess(1011, "msedge", helper.Id);

        AudioProcesses.Choose([again, helper, Browser], "msedge").ShouldBe(Browser);
    }

    [Fact]
    public void A_parent_chain_that_loops_is_not_walked_forever()
    {
        var one = new AudioProcess(5000, "msedge", 5001);
        var two = new AudioProcess(5001, "helper", 5000);

        AudioProcesses.Choose([one, two], "msedge").ShouldBe(one);
    }

    [Fact]
    public void A_name_that_is_also_part_of_another_still_finds_its_own()
    {
        var teams = new AudioProcess(3000, "Teams", Shell);
        var helper = new AudioProcess(3001, "TeamsMeetingAddin", Shell);

        AudioProcesses.Choose([helper, teams], "Teams").ShouldBe(teams);
    }

    [Fact]
    public void Two_trees_of_one_name_are_refused_with_both_named()
    {
        var second = new AudioProcess(1100, "msedge", Shell);

        var refused = Should.Throw<AudioCaptureException>(
            () => AudioProcesses.Choose([Browser, Renderer, second], "msedge"));

        refused.Message.ShouldContain("2 programs");
        refused.Message.ShouldContain("pid 1000");
        refused.Message.ShouldContain("pid 1100");
    }

    [Fact]
    public void A_name_nothing_answers_to_says_so()
    {
        Should.Throw<AudioCaptureException>(() => AudioProcesses.Choose([Browser, Teams], "zoom"))
            .Message.ShouldContain("zoom");
    }

    [Fact]
    public void Naming_nothing_asks_for_a_name_rather_than_guessing()
    {
        Should.Throw<AudioCaptureException>(() => AudioProcesses.Choose([Browser, Teams], " "))
            .Message.ShouldContain("by name or by process id");
    }
}
