using System.CommandLine;

using MeetingTranscriber.Audio;
using MeetingTranscriber.Cli.Audio;
using MeetingTranscriber.Cli.Deepgram;
using MeetingTranscriber.Cli.Diagnostics;
using MeetingTranscriber.Cli.Meetings;
using MeetingTranscriber.Cli.Summaries;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Cli;

public enum ExitCode
{
    Ok = 0,
    Refused = 1,
    Misused = 2,
}

// A refusal from the corpus or the input, as opposed to a line typed wrong.
public sealed class CommandException(string message) : Exception(message);

// A line typed wrong that only the command can tell, such as two flags that contradict each other.
public sealed class UsageException(string message) : Exception(message);

// Every command calls the same services the application uses; there is no second pipeline here.
public static class Cli
{
    public static int Run(IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
    {
        RootCommand root = new("Records meetings, transcribes them with Deepgram and keeps them as a local corpus.");
        Command[] commands =
        [
            .. DiagnosticCommands.Commands(),
            .. MeetingCommands.Commands(),
            .. AudioCommands.Commands(),
            .. RecordingCommands.Commands(),
            WordsCommands.Command(),
            .. DeepgramCommands.Commands(),
            ClaudeCodeCommands.Command(),
            KeyCommands.Command(),
        ];

        foreach (var command in commands)
        {
            root.Add(command);
        }

        // An @ token is a query, a title or a path here, never a response file.
        var parsed = root.Parse(arguments, new ParserConfiguration { ResponseFileTokenReplacer = null });
        var at = parsed.CommandResult.Command;

        if (parsed.Errors.Count > 0)
        {
            return (int)Misused(root, at, [.. parsed.Errors.Select(wrong => wrong.Message)], error);
        }

        try
        {
            return parsed.Invoke(new InvocationConfiguration
            {
                Output = output,
                Error = error,
                EnableDefaultExceptionHandler = false,
            });
        }
        catch (UsageException misused)
        {
            return (int)Misused(root, at, [misused.Message], error);
        }
        catch (Exception refused) when (IsRefusal(refused))
        {
            error.WriteLine(Said(refused));
            return (int)ExitCode.Refused;
        }
    }

    // A line that may carry a secret is never quoted back, in any spelling.
    private static ExitCode Misused(RootCommand root, Command at, IReadOnlyList<string> said, TextWriter error)
    {
        IReadOnlyList<string> lines = at.Name == KeyCommands.Name ? [KeyCommands.SecretLineMessage] : said;
        foreach (var line in lines)
        {
            error.WriteLine(line);
        }

        error.WriteLine();
        string[] asking = at == root ? ["--help"] : [at.Name, "--help"];
        root.Parse(asking).Invoke(new InvocationConfiguration { Output = error });
        return ExitCode.Misused;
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
}
