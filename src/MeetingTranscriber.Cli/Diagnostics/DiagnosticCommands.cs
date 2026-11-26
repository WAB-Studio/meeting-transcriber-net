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
    public static int Migrate(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        arguments.EnsureNothingLeftOver();

        var made = !File.Exists(corpus.DatabasePath);
        using var context = corpus.Migrate();

        Report.Line(output, "corpus", made ? $"{corpus.Root.FullName} (made)" : corpus.Root.FullName);
        Report.Line(output, "schema", context.Database.GetAppliedMigrations().LastOrDefault() ?? "none");
        return Cli.Ok;
    }

    public static int Status(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        arguments.EnsureNothingLeftOver();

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
            return Cli.Ok;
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

        return Cli.Ok;
    }

    public static int Check(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);

        // Off by default: hashing every artifact grows with the corpus.
        var verifyContents = arguments.Flag("--verify-contents");
        arguments.EnsureNothingLeftOver();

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
            return Cli.Ok;
        }

        output.WriteLine(
            $"{problems.Count} problem(s) with the corpus, {findings.Count} thing(s) the disk and "
            + "the database disagree about.");
        return Cli.Refused;
    }

    public static int Sweep(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        arguments.EnsureNothingLeftOver();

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

        return Cli.Ok;
    }

    // Puts back a file whose row is still there, identified by its contents alone.
    public static int Restore(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        var offered = new FileInfo(arguments.Only("The file to put back"));
        arguments.EnsureNothingLeftOver();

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
        return Cli.Ok;
    }

    public static int Compact(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        arguments.EnsureNothingLeftOver();

        using var context = corpus.Write();
        var before = new FileInfo(corpus.DatabasePath).Length;
        CorpusIntegrity.Compact(context);
        var after = new FileInfo(corpus.DatabasePath).Length;

        output.WriteLine($"{before} bytes before, {after} after, and both search indexes were put back.");
        return Cli.Ok;
    }

    private static string Tally(IEnumerable<(string Name, int Count)> counted)
    {
        var rows = counted.OrderBy(row => row.Name, StringComparer.Ordinal).ToArray();
        return rows.Length == 0 ? "none" : string.Join(", ", rows.Select(row => $"{row.Count} {row.Name}"));
    }
}
