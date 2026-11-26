namespace MeetingTranscriber.Audio.Devices;

public enum EndpointKind
{
    Unsaid,

    Speakers,

    Headphones,

    Headset,

    SomethingElse,
}

public static class EndpointKinds
{
    private const int RemoteNetworkDevice = 0;
    private const int Speakers = 1;
    private const int LineLevel = 2;
    private const int Headphones = 3;
    private const int Microphone = 4;
    private const int Headset = 5;
    private const int Handset = 6;
    private const int UnknownDigitalPassthrough = 7;
    private const int Spdif = 8;
    private const int DigitalAudioDisplayDevice = 9;

    public static EndpointKind Of(int formFactor) => formFactor switch
    {
        Speakers => EndpointKind.Speakers,
        Headphones => EndpointKind.Headphones,
        Headset => EndpointKind.Headset,
        RemoteNetworkDevice
            or LineLevel
            or Microphone
            or Handset
            or UnknownDigitalPassthrough
            or Spdif
            or DigitalAudioDisplayDevice => EndpointKind.SomethingElse,

        _ => EndpointKind.Unsaid,
    };
}
