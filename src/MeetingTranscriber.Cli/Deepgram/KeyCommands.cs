using System.CommandLine;
using System.Text;

using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Cli.Deepgram;

public delegate ConsoleKeyInfo Keystroke(bool intercept);

// Whether this machine holds a Deepgram key, and setting or forgetting it. Trimming and refusing
// an empty key are DeepgramKey.Keep's. Nothing here ever writes the key or anything derived from it.
public static class KeyCommands
{
    public const string Name = "key";

    // Replaces every refusal on this command's line, so a key typed as an argument is never echoed.
    public const string SecretLineMessage =
        "This command takes nothing of its own. A Deepgram key is typed at the prompt and never on "
        + "the command line, where it would be in this machine's history and in the process list. "
        + "Run 'meeting-transcriber key --set' on its own.";

    internal static Command Command()
    {
        var set = new Option<bool>("--set") { Description = "put a key on this machine, typed at the prompt" };
        var forget = new Option<bool>("--forget") { Description = "take this machine's key away" };

        return new Command(Name, "whether this machine holds a Deepgram key, and putting one there or taking it away")
        {
            set,
            forget,
        }.Does((parsed, output) => Key(
            parsed.GetValue(set), parsed.GetValue(forget), output, DeepgramKey.OfThisInstall(), ReadHidden));
    }

    public static ExitCode Key(bool set, bool forget, TextWriter output, DeepgramKey kept, Func<string?> typed)
    {
        if (set && forget)
        {
            throw new UsageException("--set puts a key on this machine and --forget takes one away. Ask for one of them.");
        }

        if (set)
        {
            Report.Line(output, "deepgram key", "type it and press Enter. Nothing is shown as you type.");

            var secret = typed();
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw new CommandException("Nothing was typed, so nothing was kept.");
            }

            kept.Keep(secret);
            Report.Line(output, "deepgram key", "kept");
            return ExitCode.Ok;
        }

        if (forget)
        {
            kept.Forget();
            Report.Line(output, "deepgram key", "forgotten");
            return ExitCode.Ok;
        }

        Report.Line(output, "deepgram key", kept.IsThere ? "kept" : "not kept");
        return ExitCode.Ok;
    }

    // Piped input is read as a line, so a key can come from a secret store without being an argument.
    private static string? ReadHidden()
    {
        try
        {
            if (Console.IsInputRedirected)
            {
                return Console.In.ReadLine();
            }

            var typed = ReadUntilEnter(Console.ReadKey);
            Console.WriteLine();
            return typed;
        }
        catch (Exception nobodyThere) when (nobodyThere is InvalidOperationException or IOException)
        {
            return null;
        }
    }

    // Every keystroke intercepted, so the key never appears on screen.
    public static string ReadUntilEnter(Keystroke pressed)
    {
        var typed = new StringBuilder();
        while (true)
        {
            var key = pressed(intercept: true);

            if (key.Key is ConsoleKey.Enter)
            {
                return typed.ToString();
            }

            if (key.Key is ConsoleKey.Backspace)
            {
                // A whole surrogate pair: half of one left in a key fails every Deepgram call.
                var last = typed.Length - 1;
                if (last >= 0)
                {
                    var pair = last > 0 && char.IsLowSurrogate(typed[last]) && char.IsHighSurrogate(typed[last - 1]);
                    typed.Length = pair ? last - 1 : last;
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }
    }
}
