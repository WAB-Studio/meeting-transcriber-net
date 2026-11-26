using System.CommandLine;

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

    internal static IEnumerable<Command> Commands()
    {
        yield return ImportResponse();
        yield return ImportAudio();

        var rendering = Corpus.Given();
        var meeting = new Argument<Guid>("meeting-id") { Description = "the meeting to render" };
        yield return new Command("render", "produce one meeting's turns and files again from its response")
        {
            meeting,
            rendering,
        }.Does((parsed, output) => Render(new Corpus(parsed.GetRequiredValue(rendering)), parsed.GetValue(meeting), output));

        yield return Corpus.Over("rebuild", "the same for every meeting, then both search indexes", Rebuild);

        var searching = Corpus.Given();
        var query = new Argument<string>("query") { Description = "what to look for, in the index's own syntax" };
        var limit = Syntax.Positive("--limit", "how many hits at most");
        limit.DefaultValueFactory = _ => CorpusSearch.DefaultLimit;
        yield return new Command("search", "ask the corpus, in the index's own query syntax")
        {
            query,
            searching,
            limit,
        }.Does((parsed, output) => Search(
            new Corpus(parsed.GetRequiredValue(searching)), parsed.GetRequiredValue(query), parsed.GetValue(limit), output));
    }

    // With --meeting the response belongs to a meeting already here, which already says when it
    // was and what it was recorded as, so those flags are refused. --as-next-version files a paid
    // re-transcription the corpus refused earlier, with no new charge.
    private static Command ImportResponse()
    {
        var corpus = Corpus.Given();
        var response = new Argument<FileInfo>("response") { Description = $"the {ResponseVersions.First} to import" };
        var meeting = new Option<Guid?>("--meeting") { Description = "the meeting it was recorded from" };
        var asNextVersion = new Option<bool>("--as-next-version")
        {
            Description = "with --meeting: file a response the corpus refused as its next version",
        };
        var startedAt = Syntax.Instant("--started-at", "without --meeting: when the meeting started");
        var profile = Syntax.Profile("--profile", "without --meeting: multichannel or diarize");
        var language = Syntax.Language("--language", $"without --meeting: what it is spoken in, {DefaultLanguage} unless said");
        var title = new Option<string?>("--title") { Description = "without --meeting: what it is called" };
        var about = new Option<string?>("--context") { Description = "without --meeting: what it was about" };

        var command = new Command(
            "import-response",
            "file a paid response — onto the meeting it was recorded from, or as a meeting of its own — and render "
            + "everything derived from it")
        {
            response,
            corpus,
            meeting,
            asNextVersion,
            startedAt,
            profile,
            language,
            title,
            about,
        };

        // The whole line is checked before the corpus opens, so a line typed wrong refuses for that.
        command.Validators.Add(line =>
        {
            bool Given(Option option) => line.GetResult(option) is { Implicit: false };

            if (Given(meeting))
            {
                Option[] answered = [.. new Option[] { about, language, profile, startedAt, title }.Where(Given)];
                if (answered.Length > 0)
                {
                    line.AddError(
                        $"This command takes no {string.Join(", ", answered.Select(option => option.Name))}. This command "
                        + "is given --meeting, and that meeting already says when it was, what it was recorded as and "
                        + "what was spoken in it.");
                }

                return;
            }

            if (Given(asNextVersion))
            {
                line.AddError("--as-next-version files onto a meeting already here, and needs --meeting <id>.");
            }

            foreach (var needed in new Option[] { startedAt, profile }.Where(option => !Given(option)))
            {
                line.AddError($"{needed.Name} is needed without --meeting, and it takes a value.");
            }
        });

        return command.Does((parsed, output) =>
        {
            var file = parsed.GetRequiredValue(response);
            using var context = new Corpus(parsed.GetRequiredValue(corpus)).Write();

            if (parsed.GetValue(meeting) is not { } onto)
            {
                var details = new MeetingDetails(
                    parsed.GetValue(startedAt)!.Value,
                    parsed.GetValue(profile)!.Value,
                    parsed.GetValue(language) ?? DefaultLanguage,
                    parsed.GetValue(title),
                    parsed.GetValue(about));

                return ReportFiled(output, MeetingIntake.Receive(context, file, details, Clock.Now()));
            }

            return parsed.GetValue(asNextVersion)
                ? ImportAsNextVersion(context, onto, file, output)
                : ReportFiled(output, MeetingIntake.ReceiveInto(context, onto, file, Clock.Now()));
        });
    }

    // No --profile: what the audio is gets decided from the file and its folder. The other flags
    // are for a folder with no card; one that disagrees with the card is refused by AudioIntake.
    private static Command ImportAudio()
    {
        var corpus = Corpus.Given();
        var audio = new Argument<FileInfo>("file.wav") { Description = "the audio file to bring in" };
        var startedAt = Syntax.Instant("--started-at", "when the meeting started, if its folder does not say");
        var language = Syntax.Language("--language", "what it is spoken in, if its folder does not say");
        var title = new Option<string?>("--title") { Description = "what it is called" };
        var about = new Option<string?>("--context") { Description = "what it was about" };

        return new Command("import-audio", "bring audio in as a meeting, as whatever the file and its folder say it is")
        {
            audio,
            corpus,
            startedAt,
            language,
            title,
            about,
        }.Does((parsed, output) => ImportAudio(
            new Corpus(parsed.GetRequiredValue(corpus)),
            parsed.GetRequiredValue(audio),
            new BroughtDetails(
                parsed.GetValue(startedAt),
                parsed.GetValue(language),
                parsed.GetValue(title),
                parsed.GetValue(about),
                LanguageWhenNothingSays: DefaultLanguage),
            output));
    }


    public static ExitCode ImportAudio(Corpus corpus, FileInfo audio, BroughtDetails details, TextWriter output)
    {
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
        return ExitCode.Ok;
    }

    public static ExitCode Render(Corpus corpus, Guid meeting, TextWriter output)
    {
        using var context = corpus.Write();
        var rendered = MeetingRenderer.Render(context, meeting, Clock.Now());

        Report.Line(output, "meeting", $"{meeting}");
        ReportRendered(output, rendered.Turns, rendered.Transcript.RelativePath, rendered.Utterances.RelativePath);
        return ExitCode.Ok;
    }

    public static ExitCode Rebuild(Corpus corpus, TextWriter output)
    {
        using var context = corpus.Write();
        var report = CorpusRebuild.Run(context, Clock.Now());

        output.WriteLine(report.ToString());
        return report.CouldNotRebuild.Count == 0 ? ExitCode.Ok : ExitCode.Refused;
    }

    public static ExitCode Search(Corpus corpus, string query, int limit, TextWriter output)
    {
        using var context = corpus.Read();
        var hits = CorpusSearch.Find(context, query, limit);

        foreach (var hit in hits)
        {
            output.WriteLine($"{hit.MeetingId}  {hit.StartedAt}  {hit.Title ?? "untitled"}");
            output.WriteLine($"  {Anchor(hit)}  {hit.Snippet}");
        }

        output.WriteLine($"{hits.Count} hit(s).");
        return ExitCode.Ok;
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

    private static ExitCode ImportAsNextVersion(CorpusDbContext context, Guid meeting, FileInfo response, TextWriter output)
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

        return ExitCode.Ok;
    }

    private static ExitCode ReportFiled(TextWriter output, ReceivedMeeting received)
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

        return ExitCode.Ok;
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
