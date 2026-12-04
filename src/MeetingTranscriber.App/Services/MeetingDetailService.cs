using MeetingTranscriber.Domain.Meetings.Labels;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.App.Services;

public sealed record MeetingDetail(
    MeetingSnapshot Read,
    IReadOnlyList<LabelPath> Labels,
    IReadOnlyList<MeetingType> Types,
    SpeakerMap Voices,
    IReadOnlyList<MarkedTurn> Turns,
    IReadOnlySet<MeetingPart> Removable);

public sealed class MeetingDetailService(TimeProvider clock) : IMeetingDetailService
{
    public MeetingDetail Read(DirectoryInfo root, Guid meeting) => Open(root, context =>
    {
        var read = new MeetingRepository(context, clock).Of(meeting);
        read = read with { Insights = read.Insights.Rewritten(MeetingRenderer.Correcting(context, meeting)) };
        var removal = new MeetingRemoval(context, Now());

        return new MeetingDetail(
            read,
            LabelTree.OfMeeting(context, meeting),
            [.. context.MeetingTypes.AsNoTracking()
                .Where(type => context.MeetingTypeLinks.Any(link => link.MeetingId == meeting && link.MeetingTypeId == type.Id))
                .OrderBy(type => type.Name)],
            new MeetingSpeakerRepository(context, clock).Heard(meeting),
            read.Progress.Stage is MeetingStage.Transcribed or MeetingStage.Summarised ? MeetingRenderer.AsReadMarked(context, meeting) : [],
            Enum.GetValues<MeetingPart>().Where(part => removal.WhyNot(meeting, part) is null).ToHashSet());
    });

    public MeetingProgress Work(DirectoryInfo root, Guid meeting) => Open(root, context => new MeetingJobs(context, clock).On(meeting));

    // Queues the next stage: a transcription sends the audio to Deepgram and spends credits.
    public void Take(DirectoryInfo root, Guid meeting) => Open(root, context => new MeetingJobs(context, clock).Take(meeting));

    public void Decline(DirectoryInfo root, Guid meeting) => Open(root, context => new MeetingJobs(context, clock).Decline(meeting));

    public void SummariseAgain(DirectoryInfo root, Guid meeting) => Open(root, context => new MeetingJobs(context, clock).SummariseAgain(meeting));

    public void StopSummary(DirectoryInfo root, Guid meeting) => Open(root, context => new MeetingJobs(context, clock).StopSummary(meeting));

    public void Name(DirectoryInfo root, Guid meeting, string title) => Open(root, context => new MeetingRepository(context, clock).Name(meeting, title));

    public void ShowSummary(DirectoryInfo root, Guid meeting, Guid run) => Open(root, context => new MeetingRepository(context, clock).ShowSummary(meeting, run));

    // Deletes files from the corpus, the paid transcript among them; WhyNot refuses while work is under way.
    public RemovalRefusal? Remove(DirectoryInfo root, Guid meeting, MeetingPart part) => Open(root, context =>
    {
        var removal = new MeetingRemoval(context, Now());

        if (removal.WhyNot(meeting, part) is { } why)
        {
            return why;
        }

        removal.Remove(meeting, part);
        return (RemovalRefusal?)null;
    });

    public void Archive(DirectoryInfo root, Guid meeting, bool archiving) => Open(root, context =>
    {
        var removal = new MeetingRemoval(context, Now());

        if (archiving)
        {
            removal.Archive(meeting);
        }
        else
        {
            removal.PutBack(meeting);
        }
    });

    private UtcTimestamp Now() => UtcTimestamp.From(clock.GetUtcNow());

    private static T Open<T>(DirectoryInfo root, Func<CorpusDbContext, T> read)
    {
        using var context = CorpusDatabase.Open(root);
        return read(context);
    }

    private static void Open(DirectoryInfo root, Action<CorpusDbContext> write)
    {
        using var context = CorpusDatabase.Open(root);
        write(context);
    }
}
