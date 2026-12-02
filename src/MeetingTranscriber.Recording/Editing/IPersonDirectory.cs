using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.Recording.Editing;

public sealed record ListedPerson(Person Person, int Meetings);

public interface IPersonDirectory
{
    PeopleAround Around(DirectoryInfo root, PersonLookupContext openedOver);

    IReadOnlyList<ListedPerson> All(DirectoryInfo root);

    Guid Add(DirectoryInfo root, string name);

    Person? Rename(DirectoryInfo root, Person person, string displayName);

    bool Delete(DirectoryInfo root, Person person);
}
