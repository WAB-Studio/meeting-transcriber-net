namespace MeetingTranscriber.Audio;

public interface IAlignedAudio
{
    void Write(ReadOnlySpan<short> frames);
}
