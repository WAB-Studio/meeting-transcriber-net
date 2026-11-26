using System.Diagnostics;
using System.IO;

namespace MeetingTranscriber.UiProbe;

// The script host: a whole walk in one process, repeatable and pasteable, with an exit code a
// script can branch on. Freshness is checked once at Session.Open and not per verb, unlike the
// server: a script edits nothing, so a run's trees are evidence about the commit it started at.
internal static class CommandLine
{
    private const int BadScreen = 1;

    private const int BadScript = 2;

    internal const int BadProbe = 3;

    // A hold notices a crashed application within one slice.
    private static readonly TimeSpan SleepSlice = TimeSpan.FromSeconds(1);

    private const string Usage = """
        usage: dotnet run --project tools/MeetingTranscriber.UiProbe -- --out <folder> <instruction>...
               dotnet run --project tools/MeetingTranscriber.UiProbe -- --mcp

          --refused-corpus   start the application over a corpus that will not open

          see <name>          write <name>.tree.txt and <name>.png of the screen
          press <element>     do to it what pressing it does
          type <element> <text>  put text in a field
          key <element> <key>   send one key to it: enter, escape, tab, space, up or down
          choose <list> <item>  pick a named thing out of a list
          wait <element>      stop until it is on a screen, and make that screen the one the
                              rest of the script is about
          sleep <seconds>     let that long pass, touching nothing
          kill                end the application the way a crash does
          hover <element>     put the pointer on it for two seconds and say which cursor it showed
          drag <element> <dx>,<dy>  press on it, move by that many pixels, let go; 0,0 is a click
          select <element> <text>   select those words in it by dragging the mouse across them
          size <width>x<height>     set the window to that many physical pixels

        While an application is open the probe owns the front of the desktop, and hover, drag and
        select also own the mouse: do not use the machine while one runs.

        An element is named by the x:Name the XAML gave it, or by the words on it. A press whose
        effect is about to be photographed needs a wait after it — that is the only thing here
        that synchronises. type leaves text in a field without a key going down, so a field that
        commits on enter takes a key after it. For example, opening the application and walking to
        the meetings:

          --out probe see recorder press MeetingsButton wait RefreshButton see meetings

        sleep is for the one screen that is a function of elapsed real time — a meeting running —
        because wait is capped at fifteen seconds and returns on the first frame that matches.
        kill is for what a start finds after a crash: nothing works after it, so it is a script's
        last instruction and the next run is what reads what it left behind. Give that run an --out
        of its own — a folder is emptied of trees and pictures when a run starts, so the second half
        of a two-run walk would take the first half's with it.

          --out crash choose MicrophonePicker fifine choose SourcePicker "All audio"
            choose SpokenPicker English press RecordButton sleep 60 see running kill

        Record is disabled until the microphone, what channel 0 follows and what will be spoken
        have each been chosen, so a script that presses it says all three first.

        --mcp serves the same verbs to an agent over the Model Context Protocol instead, holding
        one application open across turns; there a turn is how time passes, so it has no sleep.
        See docs/ui-probe.md.

        Exit: 0 it ran, 1 the screen or the application failed it, 2 the script was wrong,
        3 the probe broke.
        """;

    internal static int Run(string[] args)
    {
        string? folder = null;
        var refusedCorpus = false;
        var words = new List<string>();
        IReadOnlyList<Instruction> script;

        try
        {
            for (var at = 0; at < args.Length; at++)
            {
                switch (args[at])
                {
                    case "--out":
                        folder = ++at < args.Length ? args[at] : throw new ProbeException("--out wants a value after it.");
                        break;
                    case "--refused-corpus":
                        refusedCorpus = true;
                        break;
                    case "--help" or "-h":
                        Console.WriteLine(Usage);
                        return BadScript;
                    default:
                        words.Add(args[at]);
                        break;
                }
            }

            if (folder is null || words.Count == 0)
            {
                Console.Error.WriteLine(Usage);
                return BadScript;
            }

            script = Instruction.Read(words);

            // Before anything starts, so a bad --out is the script being wrong.
            ClearOutput(folder);
        }
        catch (ProbeException wrong)
        {
            Console.Error.WriteLine(wrong.Message);
            return BadScript;
        }

        try
        {
            RunScript(folder, script, refusedCorpus);
            return 0;
        }
        catch (ProbeException failure)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine(failure.Message);
            return BadScreen;
        }
        catch (Exception broke)
        {
            // Caught so the `using` that closes the application runs; an unhandled exception
            // would terminate the process at the throw.
            Console.Error.WriteLine();
            Console.Error.WriteLine($"The probe broke rather than finding anything: {broke}");
            return BadProbe;
        }
    }

    private static void RunScript(string folder, IReadOnlyList<Instruction> script, bool refusedCorpus)
    {
        var preflight = Preflight.Check();

        var corpus = refusedCorpus ? ProbeCorpus.CreateRefused() : ProbeCorpus.Create();
        using var session = Session.Open(preflight, corpus);

        Console.WriteLine(session.Description);
        Console.WriteLine(corpus.Description);

        foreach (var step in script)
        {
            Console.WriteLine($"  {step}");
            Execute(session, folder, step);
        }

        Console.WriteLine($"done, in {Path.GetFullPath(folder)}");
    }

    private static void Execute(Session session, string folder, Instruction step)
    {
        switch (step.Verb)
        {
            case Verb.See:
                See(session, folder, step.Subject);
                break;
            case Verb.Press:
                session.Press(step.Subject);
                break;
            case Verb.Type:
                session.Type(step.Subject, step.Detail);
                break;
            case Verb.Key:
                session.Key(step.Subject, step.Detail);
                break;
            case Verb.Choose:
                session.Choose(step.Subject, step.Detail);
                break;
            case Verb.Sleep:
                // The host's own: over the server, a turn is how time passes.
                Sleep(session, Instruction.Seconds(step.Subject));
                break;
            case Verb.Kill:
                session.Kill();
                break;
            case Verb.Wait:
                Console.WriteLine($"    on \"{session.Wait(step.Subject)}\"");
                break;
            case Verb.Hover:
                Console.WriteLine($"    {session.Hover(step.Subject)}");
                break;
            case Verb.Drag:
                var (dx, dy) = Instruction.Offset(step.Detail);
                Console.WriteLine($"    {session.Drag(step.Subject, dx, dy)}");
                break;
            case Verb.Select:
                Console.WriteLine($"    {session.Select(step.Subject, step.Detail)}");
                break;
            case Verb.Size:
                var (width, height) = Instruction.Dimensions(step.Subject);
                Console.WriteLine($"    {session.Size(width, height)}");
                break;
            default:
                // A verb added and not wired here would otherwise run, do nothing and exit 0.
                throw new ProbeException($"\"{step.Verb}\" is not wired into the command line.");
        }
    }

    private static void Sleep(Session session, TimeSpan wanted)
    {
        var spent = Stopwatch.StartNew();

        while (true)
        {
            if (session.HasGone)
            {
                throw new ProbeException(
                    $"The application went {spent.Elapsed.TotalSeconds:0} seconds into a "
                    + $"{wanted.TotalSeconds:0} second hold — it crashed, or something closed it.");
            }

            var left = wanted - spent.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                return;
            }

            Thread.Sleep(left < SleepSlice ? left : SleepSlice);
        }
    }

    private static void See(Session session, string folder, string name)
    {
        var tree = Path.Combine(folder, $"{name}.tree.txt");
        try
        {
            var screen = session.See();
            var picture = Path.Combine(folder, $"{name}.png");
            File.WriteAllBytes(picture, screen.Picture);
            File.WriteAllText(tree, screen.Tree);

            Console.WriteLine($"    {Path.GetFileName(tree)} and {Path.GetFileName(picture)} ({screen.Size})");
        }
        catch (ScreenshotException noPicture)
        {
            File.WriteAllText(tree, noPicture.Tree);

            throw new ProbeException(
                $"{noPicture.Message} {Path.GetFileName(tree)} was written anyway — the tree read "
                + "whole, and only the picture is missing.");
        }
    }

    // Emptied so yesterday's tree cannot pass for this run's, and only a folder holding nothing but
    // probe output, since the path comes off a command line.
    private static void ClearOutput(string folder)
    {
        Directory.CreateDirectory(folder);

        var artifacts = new List<string>();
        foreach (var there in Directory.EnumerateFileSystemEntries(folder))
        {
            if (Directory.Exists(there)
                || !(there.EndsWith(".tree.txt", StringComparison.OrdinalIgnoreCase)
                    || there.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ProbeException(
                    $"{Path.GetFullPath(folder)} holds {Path.GetFileName(there)}, which is not "
                    + "something a probe wrote. Point --out at a folder of its own.");
            }

            artifacts.Add(there);
        }

        artifacts.ForEach(File.Delete);
    }
}
