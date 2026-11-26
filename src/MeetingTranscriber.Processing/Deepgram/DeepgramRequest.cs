using System.Security.Cryptography;
using System.Text;

using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Processing.Deepgram;

public sealed record DeepgramRequest
{
    public const string Model = "nova-3";

    public const string Diarizer = "v2";

    private const string Listen = "v1/listen";

    public DeepgramRequest(SourceProfile profile, string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        Profile = profile;
        Language = language.Trim();
        Options = OptionsFor(profile, Language);
        BillableConfigHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Options)));
    }

    public static Uri Deepgram { get; } = new("https://api.deepgram.com/");

    public SourceProfile Profile { get; }

    public string Language { get; }

    public string Options { get; }

    public string BillableConfigHash { get; }

    public Uri At() => new(Deepgram, $"{Listen}?{Options}");

    private static string OptionsFor(SourceProfile profile, string language)
    {
        var options = new List<string>
        {
            $"model={Model}",
            $"language={Uri.EscapeDataString(language)}",
            "smart_format=true",
            "utterances=true",
        };

        if (profile.RequestsDiarization())
        {
            options.Add($"diarize_model={Diarizer}");
        }

        if (profile.ChannelCount() > 1)
        {
            options.Add("multichannel=true");
        }

        return string.Join('&', options);
    }
}
