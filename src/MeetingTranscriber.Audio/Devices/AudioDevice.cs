namespace MeetingTranscriber.Audio.Devices;

public sealed record AudioDevice(string Id, string Name, bool IsDefault)
{
    public EndpointKind Kind { get; init; } = EndpointKind.Unsaid;

    public override string ToString() => IsDefault ? $"{Name} (default)" : Name;
}
