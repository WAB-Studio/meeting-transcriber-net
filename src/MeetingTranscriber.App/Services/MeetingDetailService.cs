using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.App.Services;

public sealed record MeetingDetail(
    MeetingAsRead Read,
    IReadOnlyList<(MeetingNodeRole Role, NodePath Path)> Filing,
    SpeakerMap Voices,
    IReadOnlyList<MarkedTurn> Turns,
    IReadOnlySet<MeetingPart> Removable);

public sealed class MeetingDetailService(TimeProvider clock)
{
    public MeetingDetail Read(DirectoryInfo root, Guid meeting)
    {
        using var context = CorpusDatabase.Open(root);
        var read = new MeetingReading(context, clock).Of(meeting);
        var removal = new MeetingRemoval(context, Now());

        return new MeetingDetail(
            read,
            new MeetingClassificationRepository(context, clock).Filing(meeting),
            new MeetingVoices(context, clock).Heard(meeting),
            read.Progress.Stage is MeetingStage.Transcribed or MeetingStage.Summarised ? MeetingRenderer.AsReadMarked(context, meeting) : [],
            Enum.GetValues<MeetingPart>().Where(part => removal.WhyNot(meeting, part) is null).ToHashSet());
    }

    public MeetingProgress Work(DirectoryInfo root, Guid meeting) => Write(root, context => new MeetingWork(context, clock).On(meeting));

    public void Take(DirectoryInfo root, Guid meeting) => Write(root, context => new MeetingWork(context, clock).Take(meeting));

    public void Decline(DirectoryInfo root, Guid meeting) => Write(root, context => new MeetingWork(context, clock).Decline(meeting));

    public void SummariseAgain(DirectoryInfo root, Guid meeting) => Write(root, context => new MeetingWork(context, clock).SummariseAgain(meeting));

    public void StopTheSummary(DirectoryInfo root, Guid meeting) => Write(root, context => new MeetingWork(context, clock).StopTheSummary(meeting));

    public void Name(DirectoryInfo root, Guid meeting, string title) => Write(root, context =>
    {
        new MeetingReading(context, clock).Name(meeting, title);
        return true;
    });

    public void ShowSummary(DirectoryInfo root, Guid meeting, Guid run) => Write(root, context =>
    {
        new MeetingReading(context, clock).ShowSummary(meeting, run);
        return true;
    });

    public RemovalRefusal? Remove(DirectoryInfo root, Guid meeting, MeetingPart part) => Write(root, context =>
    {
        var removal = new MeetingRemoval(context, Now());

        if (removal.WhyNot(meeting, part) is { } why)
        {
            return why;
        }

        removal.Remove(meeting, part);
        return (RemovalRefusal?)null;
    });

    public void Archive(DirectoryInfo root, Guid meeting, bool archiving) => Write(root, context =>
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

        return true;
    });

    private UtcTimestamp Now() => UtcTimestamp.From(clock.GetUtcNow());

    private static T Write<T>(DirectoryInfo root, Func<CorpusDbContext, T> write)
    {
        using var context = CorpusDatabase.Open(root);
        return write(context);
    }
}
