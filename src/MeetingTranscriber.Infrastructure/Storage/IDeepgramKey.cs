namespace MeetingTranscriber.Infrastructure.Storage;

public interface IDeepgramKey
{
    bool IsThere { get; }

    void Keep(string key);

    string Read();

    void Forget();
}
