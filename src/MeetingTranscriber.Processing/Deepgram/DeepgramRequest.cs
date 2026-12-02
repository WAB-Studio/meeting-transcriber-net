using System.Security.Cryptography;
using System.Text;

using MeetingTranscriber.Domain.Audio;

namespace MeetingTranscriber.Processing.Deepgram;

// Everything here is billable configuration. The options are spelled in a fixed order and a
// switch only when it is on, because BillableConfigHash (with the audio's hash) is what decides
// whether a request was already paid for: one ask with two spellings could be paid for twice.
public sealed record DeepgramRequest
{
    public const string Model = "nova-3";

    // diarize_model, never diarize=true: the boolean is deprecated, routes to the first diarizer,
    // and a request carrying both is refused. v2 is pinned so the same ask keeps one meaning.
    public const string Diarizer = "v2";

    private const string Listen = "v1/listen";

    public DeepgramRequest(SourceProfile profile, string language)
    {
        Profile = profile;
        Language = language.Trim();

        // smart_format implies punctuate; utterances=true puts results.utterances in the response,
        // the only block the parser reads speech from. Two channels are sent as multichannel.
        var options = new List<string>
        {
            $"model={Model}",
            $"language={Uri.EscapeDataString(Language)}",
            "smart_format=true",
            "utterances=true",
            $"diarize_model={Diarizer}",
        };
        if (profile.ChannelCount() > 1)
        {
            options.Add("multichannel=true");
        }

        Options = string.Join('&', options);
        BillableConfigHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Options)));
    }

    public static Uri Deepgram { get; } = new("https://api.deepgram.com/");

    public SourceProfile Profile { get; }

    public string Language { get; }

    public string Options { get; }

    public string BillableConfigHash { get; }

    public Uri At() => new(Deepgram, $"{Listen}?{Options}");
}
