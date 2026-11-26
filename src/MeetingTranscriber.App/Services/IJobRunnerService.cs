namespace MeetingTranscriber.App.Services;

public interface IJobRunnerService
{
    void Start();

    Task StopAsync();
}
