using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Infrastructure.Meetings;

namespace MeetingTranscriber.Recording.Editing;

public sealed record ListedPerson(Person Person, int Meetings, IReadOnlyList<LabelPath> Learned, IReadOnlyList<LabelPath> Manual);

public interface IPersonDirectory
{
    IReadOnlyList<PersonCandidate> Around(DirectoryInfo root, PersonLookupContext openedOver);

    IReadOnlyList<ListedPerson> All(DirectoryInfo root);

    Guid Add(DirectoryInfo root, string name);

    Person? Rename(DirectoryInfo root, Person person, string displayName);

    bool Delete(DirectoryInfo root, Person person);
}
