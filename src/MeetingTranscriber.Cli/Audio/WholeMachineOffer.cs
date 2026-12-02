using MeetingTranscriber.Audio;

namespace MeetingTranscriber.Cli.Audio;

// The offer to record the whole machine when channel 0's program is silent or closed, at a
// prompt: said once, and taken only by somebody pressing the key after it was said. A run with
// nobody at the keyboard never takes it. The keyboard is a parameter so tests can drive consent.
public sealed class WholeMachineOffer(Action<TextWriter> take, Func<char?> typed)
{
    private const char Key = 'w';

    private bool offered;
    private bool taken;
    private bool saidItClosed;

    public static WholeMachineOffer AtThePrompt(Action<TextWriter> take) => new(take, FromTheKeyboard);

    // Called once a second by a metering loop.
    public void Consider(bool heardNothing, TextWriter output, bool wentAway = false)
    {
        if ((heardNothing || wentAway) && !offered)
        {
            offered = true;
            saidItClosed = wentAway;
            var why = wentAway
                ? "that program closed and nothing has come from it since."
                : "nothing at all has come from that program.";

            Report.Line(
                output,
                "no audio",
                $"{why} Press {Key} to record the whole "
                + "machine instead, which puts notifications and every other application in the "
                + "recording. The meeting keeps running either way.");

            // Drained after the line is on screen, so a key typed before the offer answers nothing.
            Pressed();
            return;
        }

        // Drained every second, offer or not, for the same reason.
        var pressed = Pressed();

        if (offered && !taken && wentAway && !saidItClosed)
        {
            saidItClosed = true;
            Report.Line(
                output,
                "no audio",
                $"that program has closed since, so nothing more will come from it. Press {Key} to take the offer above.");
        }

        if (offered && pressed)
        {
            Take(output);
        }
    }

    // Also what --whole-machine-at calls; an offer never made is reported and not taken.
    public void Take(TextWriter output)
    {
        if (taken)
        {
            return;
        }

        if (!offered)
        {
            Report.Line(
                output,
                "channel 0",
                "the whole machine's audio has not been offered, so there is nothing to take: "
                + "channel 0 is following its program and has neither been silent long enough nor "
                + "lost its program for the offer to be worth making. Nothing moved.");
            return;
        }

        try
        {
            take(output);
            taken = true;
        }
        catch (AudioCaptureException refused)
        {
            // Reported, not thrown: the meeting is still recording on the channel it was on.
            Report.Line(output, "channel 0", refused.Message);
        }
    }

    private bool Pressed()
    {
        var pressed = false;

        while (typed() is { } key)
        {
            pressed |= char.ToLowerInvariant(key) == Key;
        }

        return pressed;
    }

    // Never blocks: this runs inside a meeting being recorded.
    private static char? FromTheKeyboard()
    {
        try
        {
            return Console.KeyAvailable ? Console.ReadKey(intercept: true).KeyChar : null;
        }
        catch (Exception nobodyThere) when (nobodyThere is InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
