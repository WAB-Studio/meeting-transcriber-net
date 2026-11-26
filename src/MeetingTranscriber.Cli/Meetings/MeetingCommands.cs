using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording.Import;

namespace MeetingTranscriber.Cli.Meetings;

// Filing meetings, rendering them again and searching the corpus: the application's own path
// with no microphone and no provider in it.
public static class MeetingCommands
{
    internal const string DefaultLanguage = "es";

    // With --meeting the response belongs to a meeting already here, which already says when it
    // was and what it was recorded as, so those flags are refused. --as-next-version files a paid
    // re-transcription the corpus refused earlier, with no new charge.
    public static int ImportResponse(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        var response = new FileInfo(arguments.Only($"The {ResponseVersions.First} to import"));

        // The whole line is checked before the corpus opens, so a line typed wrong refuses for that.
        Func<CorpusDbContext, int> filing;
        if (arguments.Optional("--meeting") is { } named)
        {
            var asNextVersion = arguments.Flag("--as-next-version");
            var meeting = Arguments.Meeting(named);
            arguments.EnsureNothingLeftOver(
                $"This command is given --meeting, and meeting {meeting} already says when it was, what it "
                + "was recorded as and what was spoken in it.");

            filing = asNextVersion
                ? opened => ImportAsNextVersion(opened, meeting, response, output)
                : opened => ReportFiled(output, MeetingIntake.ReceiveInto(opened, meeting, response, Clock.Now()));
        }
        else
        {
            var details = new MeetingDetails(
                arguments.Instant("--started-at"),
                arguments.Profile("--profile"),
                arguments.Language("--language", DefaultLanguage),
                arguments.Optional("--title"),
                arguments.Optional("--context"));
            arguments.EnsureNothingLeftOver();

            filing = opened => ReportFiled(output, MeetingIntake.Receive(opened, response, details, Clock.Now()));
        }

        using var context = corpus.Write();
        return filing(context);
    }

    // No --profile: what the audio is gets decided from the file and its folder. The other flags
    // are for a folder with no card; one that disagrees with the card is refused by AudioIntake.
    public static int ImportAudio(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        var audio = new FileInfo(arguments.Only("The audio file to bring in"));
        var details = new BroughtDetails(
            arguments.OptionalInstant("--started-at"),
            arguments.OptionalLanguage("--language"),
            arguments.Optional("--title"),
            arguments.Optional("--context"),
            LanguageWhenNothingSays: DefaultLanguage);
        arguments.EnsureNothingLeftOver();

        using var context = corpus.Write();
        var brought = AudioIntake.Bring(context, audio, details, Clock.Now());

        Report.Line(
            output,
            "meeting",
            brought.WasAlreadyThere ? $"{brought.MeetingId} (this audio was already here)" : $"{brought.MeetingId}");
        Report.Line(
            output,
            "profile",
            brought.MixedDown
                ? $"{brought.Profile.ToWireName()} (mixed down to one track)"
                : brought.Profile.ToWireName());
        Report.Line(output, "audio", brought.Audio.RelativePath);
        Report.Line(output, "length", Report.Offset(brought.Length));
        ReportPutBack(output, brought.PutBack);
        return Cli.Ok;
    }

    public static int Render(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        var meeting = Arguments.Meeting(arguments.Only("The meeting to render"));
        arguments.EnsureNothingLeftOver();

        using var context = corpus.Write();
        var rendered = MeetingRenderer.Render(context, meeting, Clock.Now());

        Report.Line(output, "meeting", $"{meeting}");
        ReportRendered(output, rendered.Turns, rendered.Transcript.RelativePath, rendered.Utterances.RelativePath);
        return Cli.Ok;
    }

    public static int Rebuild(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        arguments.EnsureNothingLeftOver();

        using var context = corpus.Write();
        var report = CorpusRebuild.Run(context, Clock.Now());

        output.WriteLine(report.ToString());
        return report.CouldNotRebuild.Count == 0 ? Cli.Ok : Cli.Refused;
    }

    public static int Search(Arguments arguments, TextWriter output)
    {
        var corpus = Corpus.At(arguments);
        var query = arguments.Only("A query");
        var limit = arguments.Number("--limit", CorpusSearch.DefaultLimit);
        arguments.EnsureNothingLeftOver();

        using var context = corpus.Read();
        var hits = CorpusSearch.Find(context, query, limit);

        foreach (var hit in hits)
        {
            output.WriteLine($"{hit.MeetingId}  {hit.StartedAt}  {hit.Title ?? "untitled"}");
            output.WriteLine($"  {Anchor(hit)}  {hit.Snippet}");
        }

        output.WriteLine($"{hits.Count} hit(s).");
        return Cli.Ok;
    }

    // A turn hit shows its position; decisions, actions and questions also say their kind.
    private static string Anchor(SearchHit hit)
    {
        if (hit.Ordinal is not { } ordinal)
        {
            return WireNames<SearchSource>.Of(hit.Source);
        }

        var where = $"turn #{ordinal}, {Report.Offset(hit.Start ?? Duration.Zero)}";
        return hit.Source is SearchSource.Turn ? where : $"{WireNames<SearchSource>.Of(hit.Source)} at {where}";
    }

    private static int ImportAsNextVersion(CorpusDbContext context, Guid meeting, FileInfo response, TextWriter output)
    {
        var filed = MeetingIntake.ReceiveRefused(context, meeting, response, Clock.Now());
        ReportFiled(output, filed.Received);

        Report.Line(output, "run", $"{filed.RunId} (finished)");
        Report.Line(output, "job", "settled: nothing is waiting on a person");
        Report.Line(
            output,
            "refused copy",
            $"{filed.KeptPath} — filed as {filed.Received.Response.RelativePath}; nothing reads it "
            + "now and it can be deleted");

        return Cli.Ok;
    }

    private static int ReportFiled(TextWriter output, ReceivedMeeting received)
    {
        Report.Line(
            output,
            "meeting",
            received.WasAlreadyThere ? $"{received.MeetingId} (this response was already here)" : $"{received.MeetingId}");
        Report.Line(output, "response", received.Response.RelativePath);
        Report.Line(output, "manifest", received.Manifest.RelativePath);
        ReportPutBack(output, received.PutBack);
        ReportRendered(output, received.Turns, received.Transcript.RelativePath, received.Utterances.RelativePath);

        if (received.PastTheAudio is { } past)
        {
            Report.Line(
                output,
                "past audio",
                $"speech runs to {Report.Offset(past.SpeechEnds)} and this meeting's audio is "
                + $"{Report.Offset(past.Audio)} long — a voice heard after {Report.Offset(past.Audio)} "
                + "has no clip that plays");
        }

        return Cli.Ok;
    }

    // A source silently restored on the way past means the corpus had lost it: worth naming.
    private static void ReportPutBack(TextWriter output, IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            Report.Line(output, "put back", path);
        }
    }

    private static void ReportRendered(TextWriter output, int turns, string transcript, string utterances)
    {
        Report.Line(output, "turns", $"{turns}");
        Report.Line(output, "transcript", transcript);
        Report.Line(output, "utterances", utterances);
    }
}
