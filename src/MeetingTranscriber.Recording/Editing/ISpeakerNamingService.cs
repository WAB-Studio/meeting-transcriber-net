using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.Recording.Editing;

public interface ISpeakerNamingService
{
    SpeakersToName Read(DirectoryInfo root, Guid meetingId);

    int Save(DirectoryInfo root, Guid meetingId, IReadOnlyList<SpeakerChoice> answers);
}
