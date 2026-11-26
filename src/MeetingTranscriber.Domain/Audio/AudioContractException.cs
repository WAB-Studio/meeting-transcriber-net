namespace MeetingTranscriber.Domain.Audio;

public sealed class AudioContractException(string message) : InvalidOperationException(message);
