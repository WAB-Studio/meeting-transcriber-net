using MeetingTranscriber.Audio;
using MeetingTranscriber.Cli.Audio;
using MeetingTranscriber.Cli.Deepgram;
using MeetingTranscriber.Cli.Diagnostics;
using MeetingTranscriber.Cli.Meetings;
using MeetingTranscriber.Cli.Summaries;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Cli;

// A refusal from the corpus or the input, as opposed to a line typed wrong.
public sealed class CommandException(string message) : Exception(message);

// Every command calls the same services the application uses; there is no second pipeline here.
public static class Cli
{
    public const int Ok = 0;
    public const int Refused = 1;
    public const int Misused = 2;

    private static readonly Command[] Commands =
    [
        new(
            "migrate",
            $"migrate {Corpus.Option} <directory>",
            "make the corpus if there is none and bring its schema up to this build",
            DiagnosticCommands.Migrate),
        new(
            "status",
            $"status {Corpus.Option} <directory>",
            "what the corpus holds",
            DiagnosticCommands.Status),
        new(
            "check",
            $"check {Corpus.Option} <directory> [--verify-contents]",
            "whether it is sound, and what the database and the disk disagree about",
            DiagnosticCommands.Check),
        new(
            "sweep",
            $"sweep {Corpus.Option} <directory>",
            "remove the writes that never finished, which were never artifacts",
            DiagnosticCommands.Sweep),
        new(
            "restore",
            $"restore <file> {Corpus.Option} <directory>",
            "put a file the corpus records and the disk has lost back, from bytes it already describes",
            DiagnosticCommands.Restore),
        new(
            "compact",
            $"compact {Corpus.Option} <directory>",
            "reclaim space and put the search indexes back, which is never one without the other",
            DiagnosticCommands.Compact),
        new(
            "import-response",
            $"import-response <{ResponseVersions.First}> {Corpus.Option} <directory>"
            + " (--meeting <id> [--as-next-version] | --started-at <instant>"
            + " --profile <multichannel|diarize> [--title <text>] [--context <text>]"
            + " [--language <code>])",
            "file a paid response — onto the meeting it was recorded from, or as a meeting of its"
            + " own — and render everything derived from it",
            MeetingCommands.ImportResponse),
        new(
            "import-audio",
            $"import-audio <file.wav> {Corpus.Option} <directory> [--started-at <instant>]"
            + " [--language <code>] [--title <text>] [--context <text>]",
            "bring audio in as a meeting, as whatever the file and its folder say it is",
            MeetingCommands.ImportAudio),
        new(
            "render",
            $"render <meeting-id> {Corpus.Option} <directory>",
            "produce one meeting's turns and files again from its response",
            MeetingCommands.Render),
        new(
            "rebuild",
            $"rebuild {Corpus.Option} <directory>",
            "the same for every meeting, then both search indexes",
            MeetingCommands.Rebuild),
        new(
            "devices",
            "devices",
            "what this machine can record from, under the names Windows gives them",
            AudioCommands.Devices),
        new(
            "capture",
            "capture --out <directory> --seconds <n> [--meeting <id>] [--microphone <name-or-id>]"
            + " [--process <name-or-pid>] [--whole-machine-at <n>]"
            + " [--then-microphone <name-or-id> --then-microphone-at <n>]"
            + " [--then-process <name-or-pid> --then-process-at <n>]",
            "record what the machine plays, or one program, and what the microphone hears at once",
            AudioCommands.Capture),
        new(
            "record",
            $"record {Corpus.Option} <directory> --language <tag> --seconds <n>"
            + " [--microphone <name-or-id>] [--process <name-or-pid>] [--pause-at <n> --resume-at <n>]",
            "record a meeting into the corpus, pausing if asked, and stop — which starts nothing",
            RecordingCommands.Record),
        new(
            "recovery",
            $"recovery {Corpus.Option} <directory>"
            + " [--meeting <id> (--keep | --export <directory> | --discard)]",
            "what a start after a crash finds waiting, and which of the three happens to one of them",
            RecordingCommands.Recovery),
        new(
            "recordings",
            "recordings --spool <directory>",
            "which recordings nobody got to stop are waiting, and what each one is",
            AudioCommands.Recordings),
        new(
            "recover",
            "recover --in <directory> (--keep | --export <directory> | --discard)",
            "the same for one folder and no corpus: the recording beside the blocks, never a meeting",
            AudioCommands.Recover),
        new(
            "search",
            $"search <query> {Corpus.Option} <directory> [--limit <n>]",
            "ask the corpus, in the index's own query syntax",
            MeetingCommands.Search),
        new(
            "words",
            $"words {Corpus.Option} <directory> [--like <term> | --meeting <id>]",
            "how the corpus wrote something like a term, or the words it seems to keep getting wrong"
            + " — in the whole corpus or in one meeting — and no model reads anything",
            WordsCommands.Words),
        new(
            "deepgram-live",
            "deepgram-live --audio <directory> --ceiling-minutes <n> --out <directory>"
            + " [--language <code>]",
            "send known audio to the real Deepgram, under a ceiling somebody typed back, and check"
            + " what comes back against the contract rather than against words",
            DeepgramCommands.Live),
        new(
            "transcribe-again",
            $"transcribe-again <meeting-id> {Corpus.Option} <directory>",
            "send a meeting's audio to Deepgram again once its minutes are typed back, and file"
            + " what comes back beside what was already paid for",
            DeepgramCommands.TranscribeAgain),
        new(
            "claude-live",
            "claude-live --out <directory>",
            "run the real Claude Code once over a made-up meeting, with sentinels planted around it,"
            + " and say which of them reached the run — spends one run of this machine's Claude plan when the refusals hold. The"
            + " directory must be new and outside any tree holding a CLAUDE.md, such as one under %TEMP%",
            ClaudeCodeCommands.Live),
        new(
            "key",
            "key [--set | --forget]",
            "whether this machine holds a Deepgram key, and putting one there or taking it away",
            KeyCommands.Key,
            KeyCommands.SecretLineMessage),
    ];

    public static int Run(IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
    {
        if (arguments.Count == 0)
        {
            error.WriteLine(Usage());
            return Misused;
        }

        if (arguments[0] is "-h" or "--help" or "help")
        {
            output.WriteLine(Usage());
            return Ok;
        }

        try
        {
            var name = arguments[0];
            var command = Array.Find(Commands, candidate => candidate.Name == name)
                ?? throw new UsageException($"'{name}' is not a command.");

            return command.Run(Arguments.Parse(arguments.Skip(1), command.SecretLineMessage), output);
        }
        catch (UsageException misused)
        {
            error.WriteLine(misused.Message);
            error.WriteLine();
            error.WriteLine(Usage());
            return Misused;
        }
        catch (Exception refused) when (IsRefusal(refused))
        {
            error.WriteLine(Said(refused));
            return Refused;
        }
    }

    public static string Usage()
    {
        var lines = Commands.SelectMany(command => new[] { $"  {command.Usage}", $"      {command.Summary}" });

        return string.Join(
            Environment.NewLine,
            ["usage: meeting-transcriber <command> [options]", string.Empty, .. lines]);
    }

    // Failures that are answers rather than defects; anything else is a bug and surfaces as one.
    // Keep in step with the App's ScreenFailures. DbUpdateException is SQLite's own failure wrapped
    // by EF on an untransacted SaveChanges, so it is a refusal exactly like SqliteException.
    private static bool IsRefusal(Exception exception) => exception
        is CommandException
        or ClassificationException
        or AudioCaptureException
        or MeetingStageException
        or CorpusSearchException
        or IntakeException
        or RenderException
        or DeepgramResponseException
        or DeepgramCallException
        or DeepgramKeyException
        or AudioContractException
        or ArtifactException
        or RecordingException
        or SqliteException
        or DbUpdateException
        or IOException
        or UnauthorizedAccessException;

    // DbUpdateException's own message only says to look at the inner one.
    private static string Said(Exception refused) =>
        refused is DbUpdateException { InnerException: { } cause } ? cause.Message : refused.Message;

    // SecretLineMessage replaces every refusal that would quote the line, for a command whose line
    // may carry a secret.
    private sealed record Command(
        string Name,
        string Usage,
        string Summary,
        Func<Arguments, TextWriter, int> Run,
        string? SecretLineMessage = null);
}
