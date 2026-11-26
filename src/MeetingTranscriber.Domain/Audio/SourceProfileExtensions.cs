namespace MeetingTranscriber.Domain.Audio;

// Two channels are sent as `multichannel` (one speaker set per channel); one track is sent as
// `diarize`. A profile that disagrees with its audio throws rather than paying for a wrong request.
public static class SourceProfileExtensions
{
    public static int ChannelCount(this SourceProfile profile) => profile is SourceProfile.Multichannel ? 2 : 1;

    public static AudioChannel? MicrophoneChannel(this SourceProfile profile) =>
        profile is SourceProfile.Multichannel ? AudioChannel.Microphone : null;

    public static string ToWireName(this SourceProfile profile) =>
        profile is SourceProfile.Multichannel ? "multichannel" : "diarize";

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
