using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Corrections;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording;

public sealed record CorrectedWords(IReadOnlyList<TerminologyCorrection> Saved, IReadOnlyList<Guid> Rendered);

public sealed record WordsOfAMeeting(
    Meeting Meeting,
    IReadOnlyList<(Guid Node, IReadOnlyList<string> Path)> Places,
    IReadOnlyDictionary<Guid, string[]> Paths,
    UnpromptedWords Unprompted,
    IReadOnlyList<TerminologyCorrection> Made,
    IReadOnlySet<string> AlreadyWrittenByACorrection);

public sealed class CorrectingWords(TimeProvider clock)
{
    public WordsOfAMeeting Read(DirectoryInfo root, Guid meetingId)
    {
        using var context = CorpusDatabase.Open(root);

        var meeting = new MeetingRepository(context, clock).Row(meetingId);
        var classifying = new MeetingClassificationRepository(context, clock);
        var places = classifying.Places(meetingId);
        var paths = places.ToDictionary(place => place.Node, place => place.Path.ToArray());

        var made = context.TerminologyCorrections
            .AsNoTracking()
            .Where(correction => correction.MeetingId == null)
            .ToList();

        var existing = context.Nodes.AsNoTracking().Select(node => node.Id).ToHashSet();
        foreach (var node in made.Select(correction => correction.NodeId).OfType<Guid>().Distinct())
        {
            if (!paths.ContainsKey(node) && existing.Contains(node))
            {
                paths[node] = [.. classifying.PathTo(node).Nodes.Select(step => step.Name)];
            }
        }

        var written = MeetingRenderer.CorrectionsReaching(context, meetingId)
            .Select(correction => correction.CorrectText)
            .ToHashSet(StringComparer.Ordinal);

        return new WordsOfAMeeting(meeting, places, paths, FindingCorrections.UnpromptedIn(context, meetingId), made, written);
    }

    public IReadOnlyList<WrittenForm> LikeTyped(DirectoryInfo root, string typed)
    {
        using var context = CorpusDatabase.Open(root);
        return FindingCorrections.LikeTyped(context, typed);
    }

    public string AsMostOftenWritten(DirectoryInfo root, string word)
    {
        using var context = CorpusDatabase.Open(root);
        return FindingCorrections.AsMostOftenWritten(context, word);
    }

    public void AddCorrectSpelling(DirectoryInfo root, string word)
    {
        using var context = CorpusDatabase.Open(root);
        new CorpusSettings(context).AddCorrectSpelling(word, UtcTimestamp.From(clock.GetUtcNow()));
    }

    public CorrectedWords Correct(DirectoryInfo root, string right, IReadOnlyCollection<string> wrong, Guid? under)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(right);

        if (wrong.Count is 0)
        {
            throw new ArgumentException("A correction needs at least one form to replace.", nameof(wrong));
        }

        if (wrong.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("A form to replace cannot be blank.", nameof(wrong));
        }

        var saved = new List<TerminologyCorrection>();
        IReadOnlyList<Guid> touched;

        using (var context = CorpusDatabase.Open(root))
        using (var writing = context.Database.BeginTransaction())
        {
            Node? node = null;
            if (under is { } id)
            {
                node = context.Nodes.Find(id)
                    ?? throw new ArgumentException($"This corpus holds no node {id}.", nameof(under));
            }

            var layer = new CorpusEditor(context, clock);
            var inThatPlace = context.TerminologyCorrections
                .Where(correction => correction.NodeId == under && correction.MeetingId == null)
                .ToArray();

            foreach (var form in wrong
                .Select(form => form.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(form => !string.Equals(form, right.Trim(), StringComparison.Ordinal)))
            {
                foreach (var replaced in inThatPlace.Where(correction =>
                    string.Equals(correction.WrongText, form, StringComparison.OrdinalIgnoreCase)))
                {
                    layer.Drop(replaced);
                }

                saved.Add(layer.Correct(form, right.Trim(), TerminologyMatchMode.IgnoreCase, node));
            }

            writing.Commit();
            touched = OwedRenders.TouchedBy(context, saved);
        }

        var again = RenderingAgain.Each(root, touched, UtcTimestamp.From(clock.GetUtcNow()));

        if (again.NotRendered.Count > 0)
        {
            var notRendered = again.NotRendered.Select(refused => refused.Meeting).ToArray();

            throw new RenderException(
                $"{saved.Count} correction(s) of \"{right.Trim()}\" were saved, but could not be rendered for "
                + $"{notRendered.Length} meeting(s): {string.Join(", ", notRendered)}. "
                + "The next launch renders each one again.",
                notRendered);
        }

        return new CorrectedWords(saved, again.Rendered);
    }
}
