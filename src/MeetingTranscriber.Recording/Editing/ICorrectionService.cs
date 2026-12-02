using MeetingTranscriber.Domain.Knowledge;

namespace MeetingTranscriber.Recording.Editing;

public interface ICorrectionService
{
    MeetingWords Read(DirectoryInfo root, Guid meetingId);

    IReadOnlyList<WrittenForm> LikeTyped(DirectoryInfo root, string typed);

    string MostCommonSpelling(DirectoryInfo root, string word);

    void AddCorrectSpelling(DirectoryInfo root, string word);

    CorrectionResult Correct(DirectoryInfo root, string right, IReadOnlyCollection<string> wrong, Guid? under);
}
