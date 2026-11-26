using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.Recording.Editing;

public interface IPersonDirectory
{
    PeopleAround Around(DirectoryInfo root, PersonLookupContext openedOver);

    Guid Add(DirectoryInfo root, string name, Node? organization, UtcTimestamp? since);

    Person? Rename(DirectoryInfo root, Person person, string displayName);
}
