using System.CommandLine;
using System.Globalization;

using MeetingTranscriber.Cli.Meetings;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Jobs;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Cli.Deepgram;

public delegate ExitCode LiveRunSender(LiveRun run, DirectoryInfo into, string language, TextWriter output);

// Sends one file and writes the response body to `wrote`; returns how many bytes came back.
public delegate Task<long> FileTranscriber(LiveAudio sent, Stream wrote, CancellationToken stopping);

// The two commands that spend Deepgram credits. Nothing is sent, and the key is not even read,
// until somebody has typed the minutes back. The public overloads take the keyboard and the
// sender so tests can drive every refusal without a socket; the only senders that spend are
// private here and bound only by the commands built here.
public static class DeepgramCommands
{
    internal static IEnumerable<Command> Commands()
    {
        var audio = new Option<DirectoryInfo>("--audio") { Description = "the folder of known audio to send", Required = true };

        // No default ceiling: the default would be somebody's bill.
        var ceiling = Syntax.Positive(
            "--ceiling-minutes",
            "how much audio one run may send; there is no default, because the default would be somebody's bill");
        ceiling.Required = true;
        var into = new Option<DirectoryInfo>("--out") { Description = "the folder the responses land in", Required = true };
        var language = Syntax.Language(
            "--language", $"what the audio is spoken in, {MeetingCommands.DefaultLanguage} unless said");
        yield return new Command(
            "deepgram-live",
            "send known audio to the real Deepgram, under a ceiling somebody typed back, and check what comes back "
            + "against the contract rather than against words")
        {
            audio,
            ceiling,
            into,
            language,
        }.Does((parsed, output) => Live(
            parsed.GetRequiredValue(audio),
            parsed.GetValue(ceiling),
            parsed.GetRequiredValue(into),
            parsed.GetValue(language) ?? MeetingCommands.DefaultLanguage,
            output,
            ReadConfirmation,
            SendWithMachineKey));

        var corpus = Corpus.Given();
        var meeting = new Argument<Guid>("meeting-id") { Description = "the meeting to transcribe again" };
        yield return new Command(
            "transcribe-again",
            "send a meeting's audio to Deepgram again once its minutes are typed back, and file what comes back "
            + "beside what was already paid for")
        {
            meeting,
            corpus,
        }.Does((parsed, output) => TranscribeAgain(
            new Corpus(parsed.GetRequiredValue(corpus)), parsed.GetValue(meeting), output, ReadConfirmation, MachineKeySender()));
    }

    public static ExitCode Live(
        DirectoryInfo audio,
        int ceiling,
        DirectoryInfo into,
        string language,
        TextWriter output,
        Func<string?> typed,
        LiveRunSender send)
    {
        into.Refresh();
        if (!into.Exists)
        {
            throw new CommandException(
                $"There is no folder '{into.FullName}' for the responses to land in. A paid "
                + "response has to have somewhere to go before the call is made.");
        }

        // Taken before the folder is listed, since that listing decides what need not be bought.
        using var sending = SendLock.Take(into);

        // Reading every frame of every file can take minutes, so say so first.
        Report.Line(output, "reading", $"every .wav in '{audio.FullName}', counting the frames rather than believing a header.");

        var run = LiveRun.Of(audio, into, ceiling);
        run.Say(output);

        if (run.Audio.Count == 0)
        {
            Report.Line(
                output,
                "not sent",
                "every .wav in that folder already has a response where responses land, so there "
                + "was nothing left to send.");
            return ExitCode.Ok;
        }

        if (!run.UnderTheCeiling)
        {
            throw new CommandException(
                $"{run.Minutes} minute(s) of audio is over the {ceiling} minute ceiling this run "
                + "was given. Nothing was sent.");
        }

        if (!run.Confirmed(output, typed))
        {
            Report.Line(output, "not sent", "nobody typed the number, so no audio left this machine.");
            return ExitCode.Ok;
        }

        return send(run, into, language, output);
    }

    // Every refusal that needs no person comes before the cost is shown. The corpus's runner lease
    // is held throughout, so nothing else sends from this corpus meanwhile. No Ctrl+C handler: a
    // kill mid-call leaves the job running, and the next lease holder hands it to a person.
    public static ExitCode TranscribeAgain(
        Corpus corpus, Guid meeting, TextWriter output, Func<string?> typed, TranscriptionSender send)
    {
        // Before the lease: TryTake throws on a folder with no corpus.
        using var context = corpus.Write();

        using var lease = RunnerLease.TryTake(corpus.Root)
            ?? throw new CommandException(
                $"Another process is running the queue of the corpus in '{corpus.Root.FullName}' — "
                + "the application, or another command — and only one may send at a time. Close it "
                + "and run this again. Nothing was sent.");

        var settled = RestartRecovery.Recover(lease);
        foreach (var id in settled.Stopped)
        {
            Report.Line(output, "stopped", $"{id} — found running with nothing running it; it waits on a person now");
        }

        if (settled.Left.Count > 0)
        {
            throw new CommandException(
                "What an earlier run left in this corpus could not be settled first, so nothing "
                + $"was sent: {string.Join("; ", settled.Left)}");
        }

        var work = new MeetingJobs(context, TimeProvider.System);
        work.EnsureCanTranscribeAgain(meeting);

        var row = context.Meetings.AsNoTracking().First(candidate => candidate.Id == meeting);
        var duration = row.Duration
            ?? throw new CommandException(
                $"Meeting {meeting} has no length in this corpus, so there is no number of minutes "
                + "to agree to. Nothing was sent.");

        var responses = context.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.DeepgramResponse)
            .ToList()
            .OrderBy(artifact => ResponseVersions.VersionOf(artifact))
            .ToList();

        var namesBefore = CountPersonNames(context, meeting);
        var minutes = CostConfirmation.Minutes(duration);

        Report.Line(output, "meeting", $"{meeting}");
        Report.Line(output, "audio", $"{Report.Offset(duration)} ({minutes} minute(s))");

        foreach (var response in responses)
        {
            Report.Line(output, "response", response.RelativePath);
        }

        if (namesBefore > 0)
        {
            Report.Line(
                output,
                "names",
                $"{namesBefore} voice(s) carry a name somebody gave them. A name on a voice the "
                + "new response does not have comes off.");
        }

        Report.Line(output, "account", CostConfirmation.AccountNotice);

        if (!CostConfirmation.Ask(minutes, output, typed))
        {
            Report.Line(output, "not sent", "nobody typed the number, so no audio left this machine.");
            return ExitCode.Ok;
        }

        var approvedAt = Clock.Now();
        var job = work.TranscribeAgain(meeting);

        // Closed before the call: SendAgainAsync opens its own write connections on this file.
        context.Dispose();

        var ran = JobRunner.SendAgainAsync(lease, job.Id, approvedAt, TimeProvider.System, send).GetAwaiter().GetResult();

        using var reopened = corpus.Read();
        var finished = reopened.ProcessingJobs.AsNoTracking().First(candidate => candidate.Id == job.Id);

        var series = ResponseVersions.Highest(reopened.Artifacts
            .AsNoTracking()
            .Where(artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.DeepgramResponse)
            .ToList());

        Report.Line(output, "job", WireNames<JobState>.Of(finished.State));
        Report.Line(output, "response", series.Highest!.RelativePath);
        Report.Line(output, "version", $"{series.HighestVersion}");

        foreach (var said in ran.Left)
        {
            Report.Line(output, "said", said);
        }

        if (namesBefore > 0)
        {
            Report.Line(
                output,
                "names",
                $"{CountPersonNames(reopened, meeting)} of {namesBefore} name(s) are still on a voice; the rest came off "
                + "with labels the new response does not have.");
        }

        return finished.State == JobState.Succeeded ? ExitCode.Ok : ExitCode.Refused;
    }

    // Sends files in order. Nothing retries and the first failure or broken invariant ends the
    // run: whether a failed call was charged cannot be told from here, and a response that
    // contradicts its audio means the rest should not be bought. Bytes go to a `.partial` name and
    // are renamed only once whole and checked. `stopping` (Ctrl+C) is the only bound on a provider
    // that sends headers and then goes quiet.
    public static async Task<ExitCode> SendAsync(
        LiveRun run, DirectoryInfo into, TextWriter output, FileTranscriber transcribe, CancellationToken stopping)
    {
        var stamp = LiveRun.StampOf(Clock.Now());
        var held = true;
        var stopped = false;

        for (var index = 0; index < run.Audio.Count; index++)
        {
            var sent = run.Audio[index];
            var response = new FileInfo(Path.Combine(into.FullName, LiveRun.ResponseNamed(sent.File, stamp)));
            var partial = new FileInfo(response.FullName + RecordingFiles.UnfinishedSuffix);

            // Checked before the call: a cancelled token would throw with nothing sent, and the
            // catch below would wrongly say the file may have been charged.
            if (stopping.IsCancellationRequested)
            {
                Report.Line(output, "stopped", "Ctrl+C, between files. Nothing was in flight.");
                ReportUnsent(output, run.Audio.Skip(index));
                stopped = true;
                break;
            }

            long bytes;
            try
            {
                await using (var stream = partial.Create())
                {
                    bytes = await transcribe(sent, stream, stopping).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                // Ctrl+C mid-call; the client's own timeout is the same type and falls through.
                DiscardOrName(partial, output);
                Report.Line(
                    output,
                    "stopped",
                    $"{sent.File.Name} — Ctrl+C, part way through the call. Whether it was charged "
                    + "for is not something this end can tell.");
                ReportUnsent(output, run.Audio.Skip(index + 1));
                stopped = true;
                break;
            }
            catch
            {
                DiscardOrName(partial, output);
                throw;
            }

            // Named before parsing, so a paid response this build cannot read is never lost.
            Report.Line(output, "sent", $"{sent.File.Name} ({Report.Offset(sent.Length)})");
            Report.Line(output, "landed", partial.FullName);
            Report.Line(output, "bytes", bytes.ToString(CultureInfo.InvariantCulture));

            var read = DeepgramTranscriptParser.ParseFile(partial.FullName, sent.Profile);
            var verdict = LiveInvariants.Of(read, sent);

            Report.Line(output, "channels", $"{read.Channels.Count}");
            Report.Line(
                output,
                "speakers",
                string.Join(", ", read.Channels.Select(channel => $"channel {channel.Index}: {channel.SpeakerLabels.Count}")));
            Report.Line(output, "turns", $"{verdict.Turns}");

            foreach (var said in verdict.WorthSaying)
            {
                Report.Line(output, "silent", said);
            }

            foreach (var broken in verdict.Broken)
            {
                Report.Line(output, "not held", broken);
            }

            if (!verdict.Held)
            {
                // Paid for, so kept; left under the working name so LiveRun.Of does not count it
                // as answered and the next run sends this file again.
                Report.Line(
                    output,
                    "kept",
                    $"{partial.FullName} — paid for and here, under a name that says it is not a "
                    + "response to read a meeting from. Run this again over the same folder and "
                    + $"'{sent.File.Name}' is sent again; the others already answered are not.");

                held = false;
                ReportUnsent(output, run.Audio.Skip(index + 1));
                break;
            }

            // Never overwrites a paid response. File.Move, not FileInfo.MoveTo: a test sweeps src/
            // for renames through a handle.
            try
            {
                File.Move(partial.FullName, response.FullName, overwrite: false);
            }
            catch (IOException) when (File.Exists(response.FullName))
            {
                throw new CommandException(
                    $"'{response.FullName}' is already there, so what just came back for "
                    + $"'{sent.File.Name}' is still at '{partial.FullName}'. Nothing here writes "
                    + "over a response somebody paid for. Move that file somewhere of its own, or "
                    + "send again into a folder that is empty.");
            }
            catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
            {
                throw new CommandException(
                    $"'{partial.FullName}' could not be moved onto '{response.FullName}', so what "
                    + $"came back for '{sent.File.Name}' is paid for and is still under its working "
                    + $"name: {refused.Message}");
            }

            Report.Line(output, "response", response.FullName);
        }

        Report.Line(
            output,
            "fixtures",
            "a response here is not a fixture. What one has to be — every word replaced from the "
            + "closed vocabulary, every timing, confidence and channel number left as sent — is in "
            + "tests/fixtures/deepgram/README.md, and there is no tool that does it to a response "
            + "from here. Nothing happens to these files automatically.");

        return held && !stopped ? ExitCode.Ok : ExitCode.Refused;
    }

    private static int CountPersonNames(CorpusDbContext context, Guid meeting) => context
        .SpeakerAssignments
        .AsNoTracking()
        .Count(assignment => assignment.MeetingId == meeting && assignment.AssignedBy == SpeakerAssignmentSource.Person);

    // The key is read at each call and held in no field.
    private static TranscriptionSender MachineKeySender()
    {
        var http = new HttpClient { Timeout = DeepgramTranscription.LongEnoughForAWholeMeeting };

        return async (audio, asked, response, stopping) =>
        {
            var key = DeepgramKey.OfThisInstall().Read();
            return await new DeepgramTranscription(http).SendAsync(audio, asked, key, response, stopping).ConfigureAwait(false);
        };
    }

    // Spends. The key is read only here, after confirmation. Ctrl+C cancels the body read so the
    // fragment on disk gets named instead of a kill leaving it mid-write; the handler removes
    // itself, so a second Ctrl+C kills the process as usual.
    private static ExitCode SendWithMachineKey(LiveRun run, DirectoryInfo into, string language, TextWriter output)
    {
        using var http = new HttpClient { Timeout = DeepgramTranscription.LongEnoughForAWholeMeeting };
        var transcription = new DeepgramTranscription(http);
        var key = DeepgramKey.OfThisInstall().Read();

        using var stopping = new CancellationTokenSource();
        var gate = new Lock();
        var listening = true;

        void Stop(object? sender, ConsoleCancelEventArgs pressed)
        {
            pressed.Cancel = true;
            Console.CancelKeyPress -= Stop;

            // Runs on the console's thread; the gate keeps it from cancelling a disposed source.
            lock (gate)
            {
                if (listening)
                {
                    stopping.Cancel();
                }
            }
        }

        Console.CancelKeyPress += Stop;
        try
        {
            return SendAsync(
                    run,
                    into,
                    output,
                    (sent, wrote, token) => transcription.SendAsync(
                        sent.File, new DeepgramRequest(sent.Profile, language), key, wrote, token),
                    stopping.Token)
                .GetAwaiter()
                .GetResult();
        }
        finally
        {
            Console.CancelKeyPress -= Stop;
            lock (gate)
            {
                listening = false;
            }
        }
    }

    // Zero bytes is a call that never delivered and is deleted; anything more may have been
    // charged and is kept and named.
    private static void DiscardOrName(FileInfo partial, TextWriter output)
    {
        partial.Refresh();
        if (!partial.Exists)
        {
            return;
        }

        if (partial.Length == 0)
        {
            File.Delete(partial.FullName);
            return;
        }

        Report.Line(
            output,
            "partial",
            $"{partial.FullName} — the start of an answer and not an answer. Whether it was "
            + "charged for is not something this end can tell. It is not a fixture and must not be "
            + "filed as one.");
    }

    private static void ReportUnsent(TextWriter output, IEnumerable<LiveAudio> rest)
    {
        var left = rest.ToArray();
        if (left.Length > 0)
        {
            Report.Line(
                output,
                "not sent",
                $"{string.Join(", ", left.Select(sent => sent.File.Name))} — the run stopped on the "
                + "response above rather than buying the rest of the folder on top of it.");
        }
    }

    // Redirected input or output is not a person: a piped confirmation would spend without one.
    private static string? ReadConfirmation()
    {
        try
        {
            return Console.IsInputRedirected || Console.IsOutputRedirected ? null : Console.ReadLine();
        }
        catch (Exception nobodyThere) when (nobodyThere is InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
