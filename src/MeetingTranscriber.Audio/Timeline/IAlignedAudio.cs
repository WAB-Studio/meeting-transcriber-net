namespace MeetingTranscriber.Audio.Timeline;

// Where the timeline writes its interleaved stereo frames (loopback, microphone).
public interface IAlignedAudio
{
    void Write(ReadOnlySpan<short> frames);
}
