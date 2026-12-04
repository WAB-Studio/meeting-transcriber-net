using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Corrections;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Recording.Editing;

public sealed record CorrectionResult(IReadOnlyList<TerminologyCorrection> Saved, IReadOnlyList<Guid> Rendered);

public sealed record MeetingWords(
    Meeting Meeting,
    IReadOnlyList<LabelPath> Places,
    IReadOnlyDictionary<Guid, IReadOnlyList<string>> Paths,
    SuspectWords Unprompted,
    IReadOnlyList<TerminologyCorrection> Made,
    IReadOnlySet<string> AlreadyWrittenByACorrection);

public sealed class CorrectionService(TimeProvider clock) : ICorrectionService
{
    public MeetingWords Read(DirectoryInfo root, Guid meetingId)
    {
        using var context = CorpusDatabase.Open(root);

        var meeting = new MeetingRepository(context, clock).Row(meetingId);
        var tree = LabelTree.Read(context);

        // A correction can be kept to any label the meeting is under, its own or one above them.
        var places = tree.Paths(LabelTree.OfMeeting(context, meetingId).SelectMany(path => path.Steps).Select(label => label.Id));
        var paths = tree.All.ToDictionary(path => path.Deepest.Id, path => path.Names);

        var made = context.TerminologyCorrections
            .AsNoTracking()
            .Where(correction => correction.MeetingId == null)
            .ToList();

        var written = MeetingRenderer.CorrectionsFor(context, meetingId)
            .Select(correction => correction.CorrectText)
            .ToHashSet(StringComparer.Ordinal);

        return new MeetingWords(meeting, places, paths, CorrectionFinder.FindSuspects(context, meetingId), made, written);
    }

    public IReadOnlyList<WrittenForm> LikeTyped(DirectoryInfo root, string typed)
    {
        using var context = CorpusDatabase.Open(root);
        return CorrectionFinder.LikeTyped(context, typed);
    }

    public string MostCommonSpelling(DirectoryInfo root, string word)
    {
        using var context = CorpusDatabase.Open(root);
        return CorrectionFinder.MostCommonSpelling(context, word);
    }

    public void AddCorrectSpelling(DirectoryInfo root, string word)
    {
        using var context = CorpusDatabase.Open(root);
        new CorpusSettings(context).AddCorrectSpelling(word, UtcTimestamp.From(clock.GetUtcNow()));
    }

    public CorrectionResult Correct(DirectoryInfo root, string right, IReadOnlyCollection<string> wrong, Guid? under)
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
            var layer = new TerminologyRepository(context, clock);
            var inThatPlace = context.TerminologyCorrections
                .Where(correction => correction.LabelId == under && correction.MeetingId == null)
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

                saved.Add(layer.Correct(form, right.Trim(), TerminologyMatchMode.IgnoreCase, under));
            }

            writing.Commit();
            touched = PendingRenders.AffectedBy(context, saved);
            NodexOutbox.Requeue(context, touched, UtcTimestamp.From(clock.GetUtcNow()));
        }

        var again = Rerenderer.Each(root, touched, UtcTimestamp.From(clock.GetUtcNow()));

        if (again.NotRendered.Count > 0)
        {
            var notRendered = again.NotRendered.Select(refused => refused.Meeting).ToArray();

            throw new RenderException(
                $"{saved.Count} correction(s) of \"{right.Trim()}\" were saved, but could not be rendered for "
                + $"{notRendered.Length} meeting(s): {string.Join(", ", notRendered)}. "
                + "The next launch renders each one again.",
                notRendered);
        }

        return new CorrectionResult(saved, again.Rendered);
    }
}
