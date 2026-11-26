using System.Globalization;

using MeetingTranscriber.Recording.Recorder;
using MeetingTranscriber.Recording.Recovery;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.Cli;

public static class RecordingCommands
{
    public static int Record(Arguments arguments, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);

        var corpus = Corpus.At(arguments);
        var seconds = arguments.Number("--seconds", 0);
        var language = arguments.Required("--language");
        var wanted = arguments.Optional("--microphone");
        var program = arguments.Optional("--process");
        var pauseAt = arguments.Number("--pause-at", 0);
        var resumeAt = arguments.Number("--resume-at", 0);
        arguments.EnsureNothingLeftOver();

        if (seconds <= 0)
        {
            throw new UsageException("--seconds is needed, and it takes a whole number above zero.");
        }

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
        using var recording = MeetingRecording.Start(
            context, language, microphone, follow, Clock.Now());

        Report.Line(output, "meeting", recording.MeetingId.ToString());
        Report.Line(output, "spool", recording.Spool.FullName);
        Report.Line(output, "channel 0", recording.Card.Mode.ToWireName());

        foreach (var source in recording.Sources)
        {
            Report.Line(output, $"{Name(source.Channel)} hears", source.Listening.Name);
            Report.Line(output, $"{Name(source.Channel)} format", source.Format.ToString());
        }

        Meter(recording, seconds, pauseAt, resumeAt, output);

        var finished = recording.Stop(Clock.Now());

        Report.Line(output, "length", Report.Offset(finished.Length));
        Report.Line(output, "audio", finished.Audio.RelativePath);
        Report.Line(output, "sha256", finished.Audio.Sha256);
        Report.Line(
            output,
            "size",
            string.Create(CultureInfo.InvariantCulture, $"{finished.Audio.ByteSize / 1024d / 1024d:0.0} MB"));

        Report.Line(
            output,
            "queued",
            finished.Queued.Count == 0
                ? "nothing — transcribing is a separate press"
                : string.Join(", ", finished.Queued));

        return Cli.Ok;
    }

    public static int Recovery(Arguments arguments, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);

        var corpus = Corpus.At(arguments);
        var named = arguments.Optional("--meeting");
        var keep = arguments.Flag("--keep");
        var into = arguments.Optional("--export");
        var discard = arguments.Flag("--discard");
        arguments.EnsureNothingLeftOver();

        var chosen = new[] { keep, into is not null, discard }.Count(picked => picked);
        if (named is null)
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

        if (!Guid.TryParse(named, out var meetingId))
        {
            throw new UsageException($"'{named}' is not a meeting id.");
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
            return Cli.Ok;
        }

        if (into is not null)
        {
            var taken = recording.Spooled.Export(new DirectoryInfo(into));

            foreach (var exported in taken.Exported)
            {
                Report.Line(output, $"{Name(exported.Channel)} taken out", exported.Wav.FullName);
            }

            foreach (var cannot in taken.NotMade)
            {
                Report.Line(output, $"{Name(cannot.Channel)} taken out", $"not made: {cannot.Why}");
            }

            foreach (var damaged in taken.WouldNotRead)
            {
                Report.Line(
                    output, $"{Name(damaged.Channel)} taken out", $"not read: {damaged.Why}");
            }

            return taken.Whole ? Cli.Ok : Cli.Refused;
        }

        var recovered = WaitingRecordings.Recover(context, recording, Clock.Now());

        Report.Line(output, "meeting", recovered.MeetingId.ToString());
        Report.Line(output, "length", Report.Offset(recovered.Length));
        Report.Line(output, "audio", recovered.Audio.RelativePath);
        Report.Line(output, "sha256", recovered.Audio.Sha256);
        Report.Line(
            output,
            "size",
            string.Create(CultureInfo.InvariantCulture, $"{recovered.Audio.ByteSize / 1024d / 1024d:0.0} MB"));

        return Cli.Ok;
    }

    private static int List(IReadOnlyList<WaitingRecording> waiting, TextWriter output)
    {
        if (waiting.Count == 0)
        {
            Report.Line(output, "waiting", "none");
            return Cli.Ok;
        }

        foreach (var recording in waiting)
        {
            Report.Line(
                output,
                "meeting",
                recording.MeetingId?.ToString() ?? $"unnamed, in '{recording.Folder.Name}'");
            Report.Line(
                output,
                "started",
                recording.Meeting?.StartedAt.ToString()
                    ?? recording.Spooled.Card?.StartedAt.ToString()
                    ?? "unknown");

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
                    Report.Line(output, $"{Name(source.Channel)} survived", Says(source));
                }
            }

            Report.Line(output, "choices", Choices(recording));
        }

        return Cli.Ok;
    }

    private static string Says(SurvivingSource survivor) => string.Create(
        CultureInfo.InvariantCulture,
        $"{survivor.Blocks} blocks, {Report.Offset(survivor.Covers)}, {survivor.Lost.Milliseconds} ms lost{CutOff(survivor.Discarded)}");

    private static string CutOff(long discarded) => discarded > 0
        ? string.Create(CultureInfo.InvariantCulture, $", {discarded} bytes cut off the end")
        : string.Empty;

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
            ? $"'recover --in {recording.Folder.FullName}' — this command names a recording by its "
                + $"meeting, and {why}"
            : $"export or discard — it cannot become a meeting: {why}";
    }

    private static void Meter(
        MeetingRecording recording, int seconds, int pauseAt, int resumeAt, TextWriter output)
    {
        using var interrupted = new ManualResetEventSlim(initialState: false);

        var wholeMachine = WholeMachine.AtThePrompt(said =>
        {
            recording.RecordWholeMachine();

            Report.Line(
                said,
                "channel 0",
                $"{recording.Mode.ToWireName()} — {recording.Sources.Single(source =>
                    source.Channel == AudioChannel.Loopback).Listening.Name}");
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
                    string.Join(
                        "   ",
                        recording.Sources.Select(source => $"{Name(source.Channel)} {source.Level()}")));

                wholeMachine.Consider(
                    recording.IsProgramSilent(), output, wentAway: recording.HasProgramExited());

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

    private static string Name(AudioChannel channel) =>
        channel == AudioChannel.Loopback ? "others" : "me";
}
