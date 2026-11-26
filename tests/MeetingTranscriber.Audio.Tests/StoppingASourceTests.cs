using System.Text.RegularExpressions;

using MeetingTranscriber.Testing;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public partial class StoppingASourceTests
{
    [Fact]
    public void Only_a_stream_still_inside_its_device_refuses_the_stop()
    {
        var body = TheBodyOfFinish().Match(SourceText.WithoutProse(TheSource()));

        body.Success.ShouldBeTrue(
            "CaptureSource.Finish is not where this reads for any more. What it guards is which "
            + "endings refuse a stop, and a guard that cannot find the method passes over "
            + "anything.");

        Throws().Matches(body.Value).Select(match => match.Groups[1].Value).ShouldBe(
            ["AudioDeviceWedgedException"],
            "CaptureSource.Finish refuses over something other than a stream still inside its "
            + "device, or has stopped refusing at all. A refusal added back is a source that died "
            + "and stayed dead refusing the stop again, so pressing stop on a meeting whose "
            + "microphone was unplugged refuses the meeting and leaves it to a recovery pass. The "
            + "wedged refusal taken away is worse: Finish would flush a spool the abandoned "
            + "draining thread is still writing through, and the truncated audio.wav that lands in "
            + "the corpus is hashed on the way in, after which MeetingRecordings.Filed refuses the "
            + "correct recording forever. ISC-129 is the claim on the sentence that refusal "
            + "carries.");
    }

    [GeneratedRegex(
        @"internal void Finish\(\)[\s\S]*?(?=\n\s*(?:\[|(?:public|internal|private|protected)\s))")]
    private static partial Regex TheBodyOfFinish();

    [GeneratedRegex(@"\bthrow\s+(?:new\s+)?(\w+)")]
    private static partial Regex Throws();

    private static FileInfo TheSource() =>
        RepositoryTree.At("src/MeetingTranscriber.Audio/CaptureSource.cs");
}
