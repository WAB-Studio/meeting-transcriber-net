using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.App.Services;

public interface IMeetingListService
{
    MeetingList? Read(DirectoryInfo root);

    IReadOnlyList<MeetingFound> Search(DirectoryInfo root, string typed);

    MeetingsWatch Watch(DirectoryInfo root);

    void Take(DirectoryInfo root, Guid meeting);

    void Decline(DirectoryInfo root, Guid meeting);

    void TryAgain(DirectoryInfo root, Guid meeting);

    bool Discard(DirectoryInfo root, string folder);

    bool Keep(DirectoryInfo root, string folder);
}
