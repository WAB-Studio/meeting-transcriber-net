using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Audio.Capture;

// One WASAPI block with what the device said about it: its frame position and the QPC instant it
// read that position. TimingIsSound is false on WASAPI's timestamp error: the position stands, the
// instant is not measured against. A dropped stretch shows as a jump in DevicePosition, which is
// why the data-discontinuity flag is not kept. Opening is set on the first packet of a new device.
public sealed record CapturePacket(
    AudioChannel Channel,
    long DevicePosition,
    MonotonicInstant CapturedAt,
    ReadOnlyMemory<byte> Samples,
    bool TimingIsSound = true,
    StreamFormat? Opening = null);
