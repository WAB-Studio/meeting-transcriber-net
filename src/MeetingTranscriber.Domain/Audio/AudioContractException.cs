namespace MeetingTranscriber.Domain.Audio;

public sealed class AudioContractException : InvalidOperationException
{
    public AudioContractException(string message)
        : base(message)
    {
    }

    public AudioContractException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
