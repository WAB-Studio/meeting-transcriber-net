using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.App.Services;

public interface IMeetingDetailService
{
    MeetingDetail Read(DirectoryInfo root, Guid meeting);

    MeetingProgress Work(DirectoryInfo root, Guid meeting);

    void Take(DirectoryInfo root, Guid meeting);

    void Decline(DirectoryInfo root, Guid meeting);

    void SummariseAgain(DirectoryInfo root, Guid meeting);

    void StopSummary(DirectoryInfo root, Guid meeting);

    void Name(DirectoryInfo root, Guid meeting, string title);

    void ShowSummary(DirectoryInfo root, Guid meeting, Guid run);

    RemovalRefusal? Remove(DirectoryInfo root, Guid meeting, MeetingPart part);

    void Archive(DirectoryInfo root, Guid meeting, bool archiving);
}
