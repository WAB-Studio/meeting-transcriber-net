using System.CommandLine;
using System.Globalization;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Recording.Recorder;
using MeetingTranscriber.Recording.Recovery;

namespace MeetingTranscriber.Cli.Audio;

// Recording into a corpus, and deciding about the recordings a crash left in it.
public static class RecordingCommands
{
    internal static IEnumerable<Command> Commands()
    {
        var corpus = Corpus.Given();
        var language = Syntax.Language("--language", "what the meeting is spoken in");
        language.Required = true;
        var seconds = Syntax.Positive("--seconds", "how long to record for");
        seconds.Required = true;
        var microphone = new Option<string?>("--microphone") { Description = "the microphone, by name or id" };
        var program = new Option<string?>("--process") { Description = "the one program channel 0 follows, by name or pid" };
        var pauseAt = Syntax.Positive("--pause-at", "the second to pause at");
        var resumeAt = Syntax.Positive("--resume-at", "the second to resume at");
        yield return new Command(
            "record", "record a meeting into the corpus, pausing if asked, and stop — which starts nothing")
        {
            corpus,
            language,
            seconds,
            microphone,
            program,
            pauseAt,
            resumeAt,
        }.Does((parsed, output) => Record(
            new Corpus(parsed.GetRequiredValue(corpus)),
            parsed.GetValue(seconds),
            parsed.GetRequiredValue(language)!,
            parsed.GetValue(microphone),
            parsed.GetValue(program),
            parsed.GetValue(pauseAt),
            parsed.GetValue(resumeAt),
            output));

        var deciding = Corpus.Given();
        var meeting = new Option<Guid?>("--meeting") { Description = "the recording to decide about, by its meeting" };
        var keep = new Option<bool>("--keep") { Description = "make it a meeting" };
        var into = new Option<DirectoryInfo?>("--export") { Description = "take each source out into this folder" };
        var discard = new Option<bool>("--discard") { Description = "throw it away" };
        yield return new Command(
            "recovery", "what a start after a crash finds waiting, and which of the three happens to one of them")
        {
            deciding,
            meeting,
            keep,
            into,
            discard,
        }.Does((parsed, output) => Recovery(
            new Corpus(parsed.GetRequiredValue(deciding)),
            parsed.GetValue(meeting),
            parsed.GetValue(keep),
            parsed.GetValue(into),
            parsed.GetValue(discard),
            output));
    }

    public static ExitCode Record(
        Corpus corpus, int seconds, string language, string? wanted, string? program, int pauseAt, int resumeAt, TextWriter output)
    {
        if ((pauseAt > 0) != (resumeAt > 0))
        {
            throw new UsageException("--pause-at and --resume-at are given together or not at all.");
        }

        if (pauseAt > 0 && !(pauseAt < resumeAt && resumeAt < seconds))
        {
            throw new UsageException(
                $"--pause-at {pauseAt} and --resume-at {resumeAt} have to fall inside the recording "
                + $"and in that order: 0 < pause < resume < --seconds {seconds}.");
        }

        var microphone = AudioDevices.Choose(AudioDevices.Microphones(), wanted);
        var follow = program is null ? null : AudioProcesses.Choose(AudioProcesses.Running(), program);

        using var context = corpus.Write();
        using var recording = MeetingRecording.Start(context, language, microphone, follow, Clock.Now());

        Report.Line(output, "meeting", recording.MeetingId.ToString());
        Report.Line(output, "spool", recording.Spool.FullName);
        Report.Line(output, "channel 0", recording.Card.Mode.ToWireName());

        foreach (var source in recording.Sources)
        {
            Report.Line(output, $"{ChannelName(source.Channel)} hears", source.Listening.Name);
            Report.Line(output, $"{ChannelName(source.Channel)} format", source.Format.ToString());
        }

        Meter(recording, seconds, pauseAt, resumeAt, output);

        var finished = recording.Stop(Clock.Now());

        Report.Line(output, "length", Report.Offset(finished.Length));
        Report.Line(output, "audio", finished.Audio.RelativePath);
        Report.Line(output, "sha256", finished.Audio.Sha256);
        Report.Line(output, "size", Report.Megabytes(finished.Audio.ByteSize));
        Report.Line(
            output,
            "queued",
            finished.Queued.Count == 0 ? "nothing — transcribing is a separate press" : string.Join(", ", finished.Queued));

        return ExitCode.Ok;
    }

    // Without --meeting it lists what a crash left and touches nothing. With it, one of keep,
    // export or discard must be typed: there is no default, a spool may be the only copy.
    public static ExitCode Recovery(Corpus corpus, Guid? meetingId, bool keep, DirectoryInfo? into, bool discard, TextWriter output)
    {
        var chosen = new[] { keep, into is not null, discard }.Count(picked => picked);
        if (meetingId is null)
        {
            if (chosen > 0)
            {
                throw new UsageException(
                    "--meeting <id> says which recording is being decided about. Without it this "
                    + "lists what is waiting and does nothing to any of it.");
            }

            using var listing = corpus.Read();
            return List(WaitingRecordings.In(listing), output);
        }

        if (chosen != 1)
        {
            throw new UsageException(
                "One of --keep, --export <directory> or --discard is needed, and only one. What "
                + "happens to a recording is a decision, so this command does not have a default.");
        }

        using var context = corpus.Write();
        var recording = WaitingRecordings.In(context).FirstOrDefault(waiting => waiting.MeetingId == meetingId)
            ?? throw new CommandException(
                $"No recording of meeting {meetingId} is waiting to be decided about in "
                + $"'{corpus.Root.FullName}'. Run this without --meeting to see what is.");

        Report.Line(output, "folder", recording.Folder.FullName);

        if (discard)
        {
            recording.Spooled.Discard();
            Report.Line(output, "thrown away", recording.Folder.FullName);
            return ExitCode.Ok;
        }

        if (into is not null)
        {
            var taken = recording.Spooled.Export(into);

            foreach (var exported in taken.Exported)
            {
                Report.Line(output, $"{ChannelName(exported.Channel)} taken out", exported.Wav.FullName);
            }

            foreach (var cannot in taken.NotMade)
            {
                Report.Line(output, $"{ChannelName(cannot.Channel)} taken out", $"not made: {cannot.Why}");
            }

            foreach (var damaged in taken.WouldNotRead)
            {
                Report.Line(output, $"{ChannelName(damaged.Channel)} taken out", $"not read: {damaged.Why}");
            }

            return taken.Whole ? ExitCode.Ok : ExitCode.Refused;
        }

        var recovered = WaitingRecordings.Recover(context, recording, Clock.Now());

        Report.Line(output, "meeting", recovered.MeetingId.ToString());
        Report.Line(output, "length", Report.Offset(recovered.Length));
        Report.Line(output, "audio", recovered.Audio.RelativePath);
        Report.Line(output, "sha256", recovered.Audio.Sha256);
        Report.Line(output, "size", Report.Megabytes(recovered.Audio.ByteSize));

        return ExitCode.Ok;
    }

    private static ExitCode List(IReadOnlyList<WaitingRecording> waiting, TextWriter output)
    {
        if (waiting.Count == 0)
        {
            Report.Line(output, "waiting", "none");
        }

        foreach (var recording in waiting)
        {
            Report.Line(output, "meeting", recording.MeetingId?.ToString() ?? $"unnamed, in '{recording.Folder.Name}'");
            Report.Line(
                output,
                "started",
                recording.Meeting?.StartedAt.ToString() ?? recording.Spooled.Card?.StartedAt.ToString() ?? "unknown");

            if (recording.NothingToDecideYet is { } yet)
            {
                Report.Line(output, "length", $"{yet}, so its blocks cannot be read yet");
            }
            else
            {
                var survived = recording.Read();
                Report.Line(output, "length", Report.Offset(survived.Length));

                foreach (var source in survived.Sources)
                {
                    Report.Line(
                        output,
                        $"{ChannelName(source.Channel)} survived",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{source.Blocks} blocks, {Report.Offset(source.Covers)}, {source.Lost.Milliseconds} ms lost"
                            + $"{(source.Discarded > 0 ? $", {source.Discarded} bytes cut off the end" : string.Empty)}"));
                }
            }

            Report.Line(output, "choices", Choices(recording));
        }

        return ExitCode.Ok;
    }

    private static string Choices(WaitingRecording recording)
    {
        if (recording.NothingToDecideYet is { } yet)
        {
            return $"nothing yet — {yet}";
        }

        if (recording.Unrecoverable is not { } why)
        {
            return "keep, export or discard";
        }

        return recording.MeetingId is null
            ? $"'recover --in {recording.Folder.FullName}' — this command names a recording by its meeting, and {why}"
            : $"export or discard — it cannot become a meeting: {why}";
    }

    private static void Meter(MeetingRecording recording, int seconds, int pauseAt, int resumeAt, TextWriter output)
    {
        using var interrupted = new ManualResetEventSlim(initialState: false);

        var offer = WholeMachineOffer.AtThePrompt(said =>
        {
            recording.RecordWholeMachine();
            var loopback = recording.Sources.Single(source => source.Channel == AudioChannel.Loopback);
            Report.Line(said, "channel 0", $"{recording.Mode.ToWireName()} — {loopback.Listening.Name}");
        });

        void Interrupt(object? sender, ConsoleCancelEventArgs pressed)
        {
            pressed.Cancel = true;
            interrupted.Set();
        }

        Console.CancelKeyPress += Interrupt;
        try
        {
            for (var second = 1; second <= seconds; second++)
            {
                if (interrupted.Wait(TimeSpan.FromSeconds(1)))
                {
                    Report.Line(output, "stopped", "Ctrl+C");
                    return;
                }

                if (second == pauseAt)
                {
                    recording.Pause();
                    Report.Line(output, "paused", "the meeting leaves this stretch out");
                }

                if (second == resumeAt)
                {
                    recording.Resume();
                    Report.Line(output, "resumed", string.Empty);
                }

                Report.Line(
                    output,
                    Report.Offset(Duration.FromMilliseconds(second * 1000L)),
                    string.Join("   ", recording.Sources.Select(source => $"{ChannelName(source.Channel)} {source.Level()}")));

                offer.Consider(recording.IsProgramSilent(), output, wentAway: recording.HasProgramExited());

                if (recording.Sources.Any(source => source.HasEnded))
                {
                    return;
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= Interrupt;
        }
    }

    private static string ChannelName(AudioChannel channel) => channel == AudioChannel.Loopback ? "others" : "me";
}
