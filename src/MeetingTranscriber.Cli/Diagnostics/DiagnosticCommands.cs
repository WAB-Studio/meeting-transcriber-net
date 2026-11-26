using System.CommandLine;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Cli.Diagnostics;

// Questions and safe repairs for a corpus, including one the application will not open.
public static class DiagnosticCommands
{
    internal static IEnumerable<Command> Commands()
    {
        yield return Corpus.Over("migrate", "make the corpus if there is none and bring its schema up to this build", Migrate);
        yield return Corpus.Over("status", "what the corpus holds", Status);

        var corpus = Corpus.Given();

        // Off by default: hashing every artifact grows with the corpus.
        var verifyContents = new Option<bool>("--verify-contents") { Description = "hash every artifact as well" };
        yield return new Command("check", "whether it is sound, and what the database and the disk disagree about")
        {
            corpus,
            verifyContents,
        }.Does((parsed, output) => Check(new Corpus(parsed.GetRequiredValue(corpus)), parsed.GetValue(verifyContents), output));

        yield return Corpus.Over("sweep", "remove the writes that never finished, which were never artifacts", Sweep);

        var restoring = Corpus.Given();
        var offered = new Argument<FileInfo>("file") { Description = "the file to put back" };
        yield return new Command(
            "restore", "put a file the corpus records and the disk has lost back, from bytes it already describes")
        {
            offered,
            restoring,
        }.Does((parsed, output) => Restore(
            new Corpus(parsed.GetRequiredValue(restoring)), parsed.GetRequiredValue(offered), output));

        yield return Corpus.Over(
            "compact", "reclaim space and put the search indexes back, which is never one without the other", Compact);
    }

    public static ExitCode Migrate(Corpus corpus, TextWriter output)
    {
        var made = !File.Exists(corpus.DatabasePath);
        using var context = corpus.Migrate();

        Report.Line(output, "corpus", made ? $"{corpus.Root.FullName} (made)" : corpus.Root.FullName);
        Report.Line(output, "schema", context.Database.GetAppliedMigrations().LastOrDefault() ?? "none");
        return ExitCode.Ok;
    }

    public static ExitCode Status(Corpus corpus, TextWriter output)
    {
        // The one command that opens a corpus behind this build, to say why the others refuse.
        using var context = corpus.Inspect();
        var pending = corpus.Pending(context);

        Report.Line(output, "corpus", corpus.Root.FullName);

        if (pending.Count > 0)
        {
            // Nothing is counted: this build's model does not match the corpus's columns.
            Report.Line(
                output,
                "schema",
                $"{pending.Count} migration(s) behind this build, the first being '{pending[0]}'. "
                + "'migrate' brings it up, and what it holds is counted then.");
            return ExitCode.Ok;
        }

        Report.Line(output, "schema", context.Database.GetAppliedMigrations().LastOrDefault() ?? "none");

        Report.Line(output, "meetings", Tally(context.Meetings.GroupBy(meeting => meeting.LifecycleState)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToArray()
            .Select(row => (WireNames<LifecycleState>.Of(row.Key), row.Count))));

        Report.Line(output, "turns", $"{context.Utterances.Count()}");

        Report.Line(output, "artifacts", Tally(context.Artifacts.GroupBy(artifact => artifact.Origin)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToArray()
            .Select(row => (WireNames<ArtifactOrigin>.Of(row.Key), row.Count))));

        Report.Line(output, "jobs", Tally(context.ProcessingJobs.GroupBy(job => job.State)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToArray()
            .Select(row => (WireNames<JobState>.Of(row.Key), row.Count))));

        return ExitCode.Ok;
    }

    public static ExitCode Check(Corpus corpus, bool verifyContents, TextWriter output)
    {
        // Not read-only: FTS5's integrity check is written as an INSERT.
        using var context = corpus.Write();

        var problems = CorpusIntegrity.Check(context);
        var findings = ArtifactReconciler.Check(context, verifyContents);

        foreach (var problem in problems)
        {
            output.WriteLine(problem.ToString());
        }

        foreach (var finding in findings)
        {
            output.WriteLine(finding.ToString());
        }

        if (problems.Count + findings.Count == 0)
        {
            output.WriteLine(verifyContents
                ? "Sound, and every artifact is the one its row describes."
                : "Sound, and every artifact is where its row says and the size it says.");
            return ExitCode.Ok;
        }

        output.WriteLine(
            $"{problems.Count} problem(s) with the corpus, {findings.Count} thing(s) the disk and "
            + "the database disagree about.");
        return ExitCode.Refused;
    }

    public static ExitCode Sweep(Corpus corpus, TextWriter output)
    {
        // The sweep is all filesystem, but it deletes, so the folder must open as a corpus first.
        using var context = corpus.Inspect();
        _ = corpus.Pending(context);

        var swept = ArtifactReconciler.Sweep(context);
        foreach (var file in swept.Removed)
        {
            output.WriteLine(file);
        }

        output.WriteLine($"{swept.Removed.Count} file(s) removed.");

        // Writes still open (the application running beside this) are left, and said so.
        if (swept.Left.Count > 0)
        {
            foreach (var file in swept.Left)
            {
                output.WriteLine(file);
            }

            output.WriteLine(
                $"{swept.Left.Count} left alone: something has them open. Running this again once "
                + "it has finished takes whatever it left.");
        }

        return ExitCode.Ok;
    }

    // Puts back a file whose row is still there, identified by its contents alone.
    public static ExitCode Restore(Corpus corpus, FileInfo offered, TextWriter output)
    {
        using var context = corpus.Write();
        var restored = ArtifactRestore.Restore(context, offered, Clock.Now());

        Report.Line(output, "sha256", restored.Sha256);
        foreach (var path in restored.PutBack)
        {
            Report.Line(output, "put back", path);
        }

        foreach (var path in restored.AlreadyThere)
        {
            Report.Line(output, "in place", path);
        }

        output.WriteLine($"{restored.PutBack.Count} file(s) put back, {restored.AlreadyThere.Count} already in place.");
        return ExitCode.Ok;
    }

    public static ExitCode Compact(Corpus corpus, TextWriter output)
    {
        using var context = corpus.Write();
        var before = new FileInfo(corpus.DatabasePath).Length;
        CorpusIntegrity.Compact(context);
        var after = new FileInfo(corpus.DatabasePath).Length;

        output.WriteLine($"{before} bytes before, {after} after, and both search indexes were put back.");
        return ExitCode.Ok;
    }

    private static string Tally(IEnumerable<(string Name, int Count)> counted)
    {
        var rows = counted.OrderBy(row => row.Name, StringComparer.Ordinal).ToArray();
        return rows.Length == 0 ? "none" : string.Join(", ", rows.Select(row => $"{row.Count} {row.Name}"));
    }
}
