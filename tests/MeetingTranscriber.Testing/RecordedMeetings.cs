using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Testing;

public static class RecordedMeetings
{
    private static readonly Duration AnHour = Duration.FromMilliseconds(3_600_000);

    public static Guid Recorded(
        CorpusDbContext context, SourceProfile profile, UtcTimestamp when, Duration? length = null)
    {
        var meetingId = Guid.NewGuid();

        context.Meetings.Add(new Meeting
        {
            Id = meetingId,
            Title = "la de los jueves",
            StartedAt = when,
            Duration = length ?? AnHour,
            SourceProfile = profile,
            Language = "es",
            LifecycleState = LifecycleState.Active,
            CreatedAt = when,
            UpdatedAt = when,
        });
        context.SaveChanges();

        DurableArtifact.Write(
            context,
            meetingId,
            ArtifactKind.Audio,
            CorpusFiles.PathFor(meetingId, RecordingFiles.Audio),
            when,
            into => into.Write("stands in for the recording"u8));

        return meetingId;
    }

    public static Guid Started(CorpusDbContext context, Guid meeting, UtcTimestamp when)
    {
        var job = new MeetingJobs(context, when).Take(meeting);
        job.Start(when);
        context.SaveChanges();

        return job.Id;
    }
}
