using System.CommandLine;
using System.Globalization;

using MeetingTranscriber.Processing.Corrections;

namespace MeetingTranscriber.Cli.Meetings;

// Which words the transcripts keep getting wrong. Read-only, and no model reads anything.
public static class WordsCommands
{
    internal static Command Command()
    {
        var corpus = Corpus.Given();
        var like = new Option<string?>("--like") { Description = "how the corpus wrote something like this term" };
        var meeting = new Option<Guid?>("--meeting") { Description = "the words one meeting seems to keep getting wrong" };

        return new Command(
            "words",
            "how the corpus wrote something like a term, or the words it seems to keep getting wrong — in the whole "
            + "corpus or in one meeting — and no model reads anything")
        {
            corpus,
            like,
            meeting,
        }.Does((parsed, output) => Words(
            new Corpus(parsed.GetRequiredValue(corpus)), parsed.GetValue(like), parsed.GetValue(meeting), output));
    }

    public static ExitCode Words(Corpus corpus, string? like, Guid? meetingId, TextWriter output)
    {
        if (like is not null && meetingId is not null)
        {
            throw new UsageException("--like and --meeting ask two different questions; give one.");
        }

        using var context = corpus.Read();
        if (like is not null)
        {
            var forms = CorrectionFinder.LikeTyped(context, like);
            foreach (var form in forms)
            {
                Report.Line(
                    output,
                    form.Text,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Times(form.Times)} in {form.Meetings} {Plural(form.Meetings, "meeting")}, {form.Resemblance:0.00} alike"));
            }

            output.WriteLine($"{forms.Count} {Plural(forms.Count, "way")} it was written.");
            return ExitCode.Ok;
        }

        var found = meetingId is { } id ? CorrectionFinder.FindSuspects(context, id) : CorrectionFinder.Unprompted(context);

        foreach (var suspect in found.Suspects)
        {
            Report.Line(
                output,
                suspect.Word,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Times(suspect.Times)}, heard at {suspect.MeanConfidence:0.00}, looks like {suspect.LooksLike} ({Times(suspect.LooksLikeTimes)})"));
        }

        output.WriteLine($"{found.Suspects.Count} {Plural(found.Suspects.Count, "word")} it may keep getting wrong.");

        foreach (var unread in found.Unread)
        {
            Report.Line(output, "not read", $"{unread}: its response could not be read");
        }

        return ExitCode.Ok;
    }

    private static string Times(int count) => $"{count} {Plural(count, "time")}";

    private static string Plural(int count, string noun) => count is 1 ? noun : noun + "s";
}
