using System.CommandLine;
using System.Globalization;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Audio.Devices;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio.Timeline;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Cli.Audio;

// Capture and spool recovery without a corpus: how drift and device moves get measured over
// hours without a window, and how a folder left by a crash is decided about.
public static class AudioCommands
{
    internal static IEnumerable<Command> Commands()
    {
        yield return new Command("devices", "what this machine can record from, under the names Windows gives them")
            .Does((_, output) => Devices(output));

        var folder = new Option<DirectoryInfo>("--out") { Description = "the folder to record into", Required = true };
        var seconds = Syntax.Positive("--seconds", "how long to record for");
        seconds.Required = true;
        var meeting = new Option<Guid?>("--meeting") { Description = "the meeting the recording is of" };
        var microphone = new Option<string?>("--microphone") { Description = "the microphone, by name or id" };
        var program = new Option<string?>("--process") { Description = "the one program channel 0 follows, by name or pid" };
        var wholeMachineAt = Syntax.Positive("--whole-machine-at", "the second to take the offer of the whole machine's audio");
        var thenMicrophone = new Option<string?>("--then-microphone") { Description = "the microphone channel 1 moves onto" };
        var thenMicrophoneAt = Syntax.Positive("--then-microphone-at", "the second channel 1 moves");
        var thenProcess = new Option<string?>("--then-process") { Description = "the program channel 0 moves onto" };
        var thenProcessAt = Syntax.Positive("--then-process-at", "the second channel 0 moves");
        yield return new Command(
            "capture", "record what the machine plays, or one program, and what the microphone hears at once")
        {
            folder,
            seconds,
            meeting,
            microphone,
            program,
            wholeMachineAt,
            thenMicrophone,
            thenMicrophoneAt,
            thenProcess,
            thenProcessAt,
        }.Does((parsed, output) => Capture(
            parsed.GetRequiredValue(folder),
            parsed.GetValue(seconds),
            parsed.GetValue(meeting) ?? Guid.NewGuid(),
            parsed.GetValue(microphone),
            parsed.GetValue(program),
            parsed.GetValue(wholeMachineAt),
            parsed.GetValue(thenMicrophone),
            parsed.GetValue(thenMicrophoneAt),
            parsed.GetValue(thenProcess),
            parsed.GetValue(thenProcessAt),
            output));

        var spool = new Option<DirectoryInfo>("--spool") { Description = "the folder recordings are spooled in", Required = true };
        yield return new Command("recordings", "which recordings nobody got to stop are waiting, and what each one is")
        {
            spool,
        }.Does((parsed, output) => Recordings(parsed.GetRequiredValue(spool), output));

        var recording = new Option<DirectoryInfo>("--in") { Description = "the one recording's folder", Required = true };
        var keep = new Option<bool>("--keep") { Description = "make the recording beside the blocks" };
        var into = new Option<DirectoryInfo?>("--export") { Description = "take each source out into this folder" };
        var discard = new Option<bool>("--discard") { Description = "throw the recording away" };
        yield return new Command(
            "recover", "the same for one folder and no corpus: the recording beside the blocks, never a meeting")
        {
            recording,
            keep,
            into,
            discard,
        }.Does((parsed, output) => Recover(
            parsed.GetRequiredValue(recording), parsed.GetValue(keep), parsed.GetValue(into), parsed.GetValue(discard), output));
    }

    public static ExitCode Devices(TextWriter output)
    {
        var playback = AudioDevices.DefaultPlayback();
        Report.Line(output, "playback", playback.ToString());
        Report.Line(output, "id", playback.Id);

        // Declared by the driver at install: what the jack is wired to, not what is plugged in.
        Report.Line(output, "form factor", playback.Kind.ToString());

        var microphones = AudioDevices.Microphones();
        if (microphones.Count == 0)
        {
            Report.Line(output, "microphone", "none");
        }

        foreach (var microphone in microphones)
        {
            Report.Line(output, "microphone", microphone.ToString());
            Report.Line(output, "id", microphone.Id);
        }

        return ExitCode.Ok;
    }

    // Records both sources, metering once a second, then materialises the recording and reads each
    // spool back through the recovery path. Ctrl+C stops early and still reports; a kill leaves
    // the spools. The --*-at seconds stand in for a person choosing a move at a stopwatch;
    // --whole-machine-at only takes an offer the silence rule has already made.
    public static ExitCode Capture(
        DirectoryInfo folder,
        int seconds,
        Guid meeting,
        string? wanted,
        string? program,
        int wholeMachineAt,
        string? thenMicrophone,
        int thenMicrophoneAt,
        string? thenProcess,
        int thenProcessAt,
        TextWriter output)
    {
        if (wholeMachineAt > 0 && program is null)
        {
            throw new UsageException(
                "--whole-machine-at takes the offer of the whole machine's audio, and there is no "
                + "offer without --process naming the program channel 0 is following.");
        }

        if (wholeMachineAt >= seconds)
        {
            throw new UsageException(
                $"--whole-machine-at {wholeMachineAt} falls outside a recording of {seconds} "
                + "seconds, so the move it asks for would never happen.");
        }

        if (wholeMachineAt > 0 && wholeMachineAt * 1000L < SilentProgram.Waits.Milliseconds)
        {
            throw new UsageException(
                $"--whole-machine-at {wholeMachineAt} falls before the whole machine's audio can "
                + $"have been offered: channel 0 has to have heard nothing for {SilentProgram.Waits} "
                + "first, and what is not offered cannot be taken.");
        }

        if ((thenMicrophone is null) != (thenMicrophoneAt == 0))
        {
            throw new UsageException(
                "--then-microphone and --then-microphone-at go together: one names the device "
                + "channel 1 moves onto and the other the second it moves, and neither means "
                + "anything alone.");
        }

        if (thenMicrophoneAt >= seconds)
        {
            throw new UsageException(
                $"--then-microphone-at {thenMicrophoneAt} falls outside a recording of {seconds} "
                + "seconds, so the move it asks for would never happen.");
        }

        if ((thenProcess is null) != (thenProcessAt == 0))
        {
            throw new UsageException(
                "--then-process and --then-process-at go together: one names the program channel 0 "
                + "moves onto and the other the second it moves, and neither means anything alone.");
        }

        if (thenProcessAt >= seconds)
        {
            throw new UsageException(
                $"--then-process-at {thenProcessAt} falls outside a recording of {seconds} "
                + "seconds, so the move it asks for would never happen.");
        }

        if (thenProcessAt > 0 && thenProcessAt == wholeMachineAt)
        {
            throw new UsageException(
                $"--whole-machine-at and --then-process-at both move channel 0 at second {thenProcessAt}, "
                + "and a run cannot say which of the two it made first.");
        }

        // Every endpoint is resolved before a device opens, so a bad name refuses now and not an
        // hour into the recording.
        var microphones = AudioDevices.Microphones();
        var microphone = AudioDevices.Choose(microphones, wanted);
        var moveTo = thenMicrophone is null ? null : AudioDevices.Choose(microphones, thenMicrophone);
        IReadOnlyList<AudioProcess> running = program is null && thenProcess is null ? [] : AudioProcesses.Running();
        var follow = program is null ? null : AudioProcesses.Choose(running, program);
        var thenFollow = thenProcess is null ? null : AudioProcesses.Choose(running, thenProcess);

        if (thenFollow is not null && thenFollow.Id == follow?.Id)
        {
            throw new UsageException(
                $"--process and --then-process both name '{thenFollow}', so the move would be onto "
                + "the program channel 0 is already following.");
        }

        // The session is disposed before the spools are read back: a spool still being written is
        // one this build refuses to read.
        var spools = new List<(AudioChannel Channel, FileInfo Blocks)>();
        using (var session = CaptureSession.Start(folder, meeting, microphone, follow))
        {
            Report.Line(output, "folder", folder.FullName);
            Report.Line(output, "meeting", session.Card.MeetingId.ToString());
            Report.Line(output, "channel 0", session.Mode.ToWireName());

            foreach (var source in session.Sources)
            {
                Report.Line(output, $"{ChannelName(source.Channel)} hears", source.Listening.Name);
                Report.Line(output, $"{ChannelName(source.Channel)} format", source.Format.ToString());
                Report.Line(output, $"{ChannelName(source.Channel)} opened", source.StartedAt.ToString());
            }

            Meter(session, seconds, wholeMachineAt, (thenMicrophoneAt, moveTo), (thenProcessAt, thenFollow), output);
            session.Stop();

            foreach (var source in session.Sources)
            {
                var packets = source.Packets;
                Report.Line(
                    output,
                    $"{ChannelName(source.Channel)} wrote",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{source.File.Name}, {Report.Offset(packets.Covers)}, {Report.Megabytes(source.Bytes)}, "
                        + $"loudest {source.Loudest}"));
                Report.Line(
                    output,
                    $"{ChannelName(source.Channel)} clock",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{packets.Packets} packets, {packets.Closest.Milliseconds} to {packets.Furthest.Milliseconds} ms apart, "
                        + $"{packets.Lost.Milliseconds} ms lost, {packets.Unvouched} unvouched"));
                spools.Add((source.Channel, source.File));
            }
        }

        // The capture's own mark went with the session; this one keeps a discard typed in another
        // window from renaming the folder while it is read back.
        using var reading = ReadingMark.Take(folder);

        // The meeting first: the per-source playback files are several times its size, and a disk
        // with room for only one must end up holding the meeting.
        Materialise(folder, output);

        foreach (var (channel, blocks) in spools)
        {
            string playedBack;
            try
            {
                var replayed = BlockSpool.ToWav(blocks);
                playedBack = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{BlockSpool.PlaybackFor(blocks).Name}, {replayed.Blocks} blocks{Discarded(replayed.Discarded)}");
            }
            catch (NoSinglePlaybackException cannot)
            {
                // A source whose device changed format mid-run has no single playable file, and the
                // recording is fine. Any other read failure is deliberately left to throw: this is
                // the recovery read path, and a spool it cannot read must fail the run.
                playedBack = $"not made: {cannot.Message}";
            }

            Report.Line(output, $"{ChannelName(channel)} played back", playedBack);
        }

        return ExitCode.Ok;
    }

    // Lists what a crash left in a spool folder. Reads and removes nothing.
    public static ExitCode Recordings(DirectoryInfo root, TextWriter output)
    {
        Report.Line(output, "spool", root.FullName);

        var waiting = UnfinishedRecordings.In(root);
        if (waiting.Count == 0)
        {
            Report.Line(output, "waiting", "none");
        }

        foreach (var recording in waiting)
        {
            Report.Line(output, "recording", recording.Folder.Name);
            Describe(recording, output);
            Report.Line(
                output,
                "choices",
                recording.NothingToDecideYet is { } yet ? $"nothing yet — {yet}" : "keep, export or discard");
        }

        return ExitCode.Ok;
    }

    // Keep, export or discard one spool folder. There is no default: a spool may be the only copy
    // of a meeting.
    public static ExitCode Recover(DirectoryInfo folder, bool keep, DirectoryInfo? into, bool discard, TextWriter output)
    {
        if (new[] { keep, into is not null, discard }.Count(chosen => chosen) != 1)
        {
            throw new UsageException(
                "One of --keep, --export <directory> or --discard is needed, and only one. What "
                + "happens to a recording is a decision, so this command does not have a default.");
        }

        var recording = UnfinishedRecordings.At(folder);
        Report.Line(output, "folder", recording.Folder.FullName);
        Describe(recording, output);

        // Before any of the three, so a folder still being recorded is refused in its own words.
        recording.EnsureDecidable();

        if (discard)
        {
            recording.Discard();
            Report.Line(output, "thrown away", recording.Folder.FullName);
            return ExitCode.Ok;
        }

        if (into is not null)
        {
            var taken = recording.Export(into);

            foreach (var exported in taken.Exported)
            {
                Report.Line(
                    output,
                    $"{ChannelName(exported.Channel)} taken out",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{exported.Wav.FullName}, {exported.Blocks} blocks{Discarded(exported.Discarded)}"));
            }

            foreach (var cannot in taken.NotMade)
            {
                Report.Line(output, $"{ChannelName(cannot.Channel)} taken out", $"not made: {cannot.Why}");
            }

            foreach (var damaged in taken.WouldNotRead)
            {
                Report.Line(output, $"{ChannelName(damaged.Channel)} taken out", $"not read: {damaged.Why}");
            }

            // Refused when any source could not be taken out, so a partial export is not silent.
            return taken.Whole ? ExitCode.Ok : ExitCode.Refused;
        }

        // One mark over making the recording and Keep, so no discard can land between them.
        using var reading = ReadingMark.Take(recording.Folder);

        if (recording.Sources.Count == CapturedAudio.ChannelCount)
        {
            Materialise(recording.Folder, output);
        }
        else
        {
            Report.Line(output, "recording", $"not made: {MeetingAudio.FileName} needs both sources");
        }

        foreach (var survivor in recording.Keep())
        {
            Report.Line(output, $"{ChannelName(survivor.Channel)} format", survivor.Format.ToString());
            Report.Line(
                output,
                $"{ChannelName(survivor.Channel)} kept",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{survivor.Blocks} blocks, {Report.Offset(survivor.Covers)}, "
                    + $"{survivor.Lost.Milliseconds} ms lost{Discarded(survivor.Discarded)}"));
        }

        return ExitCode.Ok;
    }

    // Makes the recording the spools become and reports its length, levels and gaps: a silent
    // microphone has to be noticed now, not after the meeting was paid to be transcribed.
    private static void Materialise(DirectoryInfo folder, TextWriter output)
    {
        Materialised recording;
        try
        {
            recording = MeetingAudio.Materialise(folder);
        }
        catch (AudioCaptureException cannot)
        {
            throw new AudioCaptureException(
                $"{cannot.Message} Every block is still in '{folder.FullName}': what could not be "
                + "made is the one file the two sources become, and 'recover --in <folder> --keep' "
                + "makes it again.",
                cannot);
        }

        Report.Line(
            output,
            "recording",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{recording.File.Name}, {Report.Offset(recording.Length)}, {recording.Frames} frames, "
                + $"{Report.Megabytes(recording.File.Length)}"));

        foreach (var source in recording.Timeline.Sources)
        {
            // The rate stays the device's label until the recording is long enough to measure it,
            // or for good once its counter was given up on.
            Report.Line(
                output,
                $"{ChannelName(source.Channel)} recorded",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"loudest {recording.Loudest(source.Channel)}, "
                    + $"{source.Missing.Milliseconds} ms missing, {source.Waited.Milliseconds} ms waited, "
                    + $"{source.MeasuredRate:0} Hz"
                    + $"{(source.CounterGivenUp ? ", counter given up on" : string.Empty)}"
                    + $"{(source.CounterUndecided ? ", counter undecided when it ended" : string.Empty)}"
                    + $"{(source.Stretches > 1 ? $", {source.Stretches} devices" : string.Empty)}"));
        }
    }

    private static void Describe(UnfinishedRecording recording, TextWriter output)
    {
        // Beside the card and not instead of it: a torn changes file still leaves the meeting named.
        if (recording.Unreadable is { } torn)
        {
            Report.Line(output, "unreadable", torn);
        }

        if (recording.Card is { } card)
        {
            Report.Line(output, "meeting", card.MeetingId.ToString());
            Report.Line(output, "started", card.StartedAt.ToString());
            Report.Line(output, "profile", card.Profile.ToWireName());
            Report.Line(output, "channel 0", card.Mode.ToWireName());

            foreach (var source in card.Sources)
            {
                Report.Line(output, $"{ChannelName(source.Channel)} heard", source.Heard);
            }
        }
        else if (recording.Unreadable is null)
        {
            Report.Line(output, "meeting", $"unnamed, there is no {SpoolManifest.FileName} here");
        }

        foreach (var change in recording.Changed)
        {
            Report.Line(
                output,
                $"{ChannelName(change.Channel)} moved",
                $"at {change.At.ToString()}, from '{change.WasHearing}' to '{change.Heard}'"
                + (change.Mode is { } mode ? $" ({mode.ToWireName()})" : string.Empty));
        }

        foreach (var source in recording.Sources)
        {
            Report.Line(output, $"{ChannelName(source.Channel)} holds", $"{source.Blocks.Name}, {Report.Megabytes(source.Bytes)}");
        }
    }

    private static string Discarded(long bytes) =>
        bytes > 0 ? string.Create(CultureInfo.InvariantCulture, $", {bytes} bytes discarded") : string.Empty;

    // Stops early on Ctrl+C or when channel 0 ends by itself. A microphone that ends keeps going:
    // following its replacement is exactly what this run is there to observe.
    private static void Meter(
        CaptureSession session,
        int seconds,
        int wholeMachineAt,
        (int At, AudioDevice? Device) microphone,
        (int At, AudioProcess? Process) program,
        TextWriter output)
    {
        using var interrupted = new ManualResetEventSlim(initialState: false);
        var listening = session.Sources.ToDictionary(source => source.Channel, source => source.Listening);

        var offer = WholeMachineOffer.AtThePrompt(said =>
        {
            session.RecordWholeMachine();
            Report.Line(said, "channel 0", $"{session.Mode.ToWireName()} — {session.On(AudioChannel.Loopback).Listening.Name}");
        });

        // Cancelled so the run can still report and read back what it recorded.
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

                Report.Line(
                    output,
                    Report.Offset(Duration.FromMilliseconds(second * 1000L)),
                    string.Join("   ", session.Sources.Select(source => $"{ChannelName(source.Channel)} {source.Level()}")));

                offer.Consider(session.IsProgramSilent(), output, wentAway: session.HasProgramExited());

                if (second == wholeMachineAt)
                {
                    offer.Take(output);
                }

                if (second == microphone.At && microphone.Device is { } moveTo)
                {
                    session.RecordFrom(moveTo);
                }

                if (second == program.At && program.Process is { } thenOnto)
                {
                    session.FollowProgram(thenOnto);
                }

                // Every move, including the ones Windows made on its own.
                foreach (var source in session.Sources)
                {
                    if (listening[source.Channel] != source.Listening)
                    {
                        Report.Line(output, ChannelName(source.Channel), $"{listening[source.Channel].Name} → {source.Listening.Name}");
                    }
                    else if (source.HasEnded)
                    {
                        Report.Line(output, ChannelName(source.Channel), "the stream ended by itself");
                    }
                }

                listening = session.Sources.ToDictionary(source => source.Channel, source => source.Listening);

                if (session.On(AudioChannel.Loopback).HasEnded)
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

    // The channel index Deepgram reports, not the device's name.
    private static string ChannelName(AudioChannel channel) => $"ch{CapturedAudio.IndexOf(channel)}";
}
