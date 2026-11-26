namespace MeetingTranscriber.Domain.Audio;

public static class SourceProfiles
{
    public static int ChannelCount(this SourceProfile profile) => profile switch
    {
        SourceProfile.Multichannel => 2,
        SourceProfile.Diarize => 1,
        _ => throw new AudioContractException($"Unknown source profile '{profile}'."),
    };

    public static AudioChannel? MicrophoneChannel(this SourceProfile profile) => profile switch
    {
        SourceProfile.Multichannel => AudioChannel.Microphone,
        SourceProfile.Diarize => null,
        _ => throw new AudioContractException($"Unknown source profile '{profile}'."),
    };

    public static bool RequestsDiarization(this SourceProfile profile)
    {
        _ = profile.ChannelCount();
        return true;
    }

    public static string ToWireName(this SourceProfile profile) => profile switch
    {
        SourceProfile.Multichannel => "multichannel",
        SourceProfile.Diarize => "diarize",
        _ => throw new AudioContractException($"Unknown source profile '{profile}'."),
    };

    public static SourceProfile FromWireName(string name) => name switch
    {
        "multichannel" => SourceProfile.Multichannel,
        "diarize" => SourceProfile.Diarize,
        _ => throw new AudioContractException($"Unknown source profile '{name}'."),
    };

    public static void EnsureChannelCount(this SourceProfile profile, int channelCount)
    {
        var expected = profile.ChannelCount();
        if (channelCount != expected)
        {
            throw new AudioContractException(
                $"Source profile '{profile.ToWireName()}' needs {expected} channel(s), got {channelCount}.");
        }
    }
}
