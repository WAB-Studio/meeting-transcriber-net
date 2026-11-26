using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio;

public sealed record CapturePacket(
    AudioChannel Channel,
    long DevicePosition,
    MonotonicInstant CapturedAt,
    ReadOnlyMemory<byte> Samples,
    bool TimingIsSound = true,
    StreamFormat? Opening = null);
