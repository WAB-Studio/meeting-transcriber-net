namespace MeetingTranscriber.Recording.Editing;

public interface INodeDetailService
{
    NodeDetails Read(DirectoryInfo root, Guid label, int limit);
}
