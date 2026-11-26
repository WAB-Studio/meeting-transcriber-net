namespace MeetingTranscriber.App.Services;

public interface IJobRunnerService
{
    // Over whichever corpus the session has open now; nothing runs without one.
    void Restart();

    // Until the next Restart, with the corpus's lease let go.
    Task PauseAsync();
}
