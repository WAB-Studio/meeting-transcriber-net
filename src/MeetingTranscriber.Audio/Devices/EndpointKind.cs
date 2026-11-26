namespace MeetingTranscriber.Audio.Devices;

// What an endpoint's driver says it is (PKEY_AudioEndpoint_FormFactor); Unsaid when it says nothing.
public enum EndpointKind
{
    Unsaid,

    Speakers,

    Headphones,

    Headset,

    SomethingElse,
}
