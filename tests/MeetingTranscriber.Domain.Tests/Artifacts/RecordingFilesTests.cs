using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Domain.Tests.Artifacts;

public class RecordingFilesTests
{
    [Theory]
    [InlineData("manifest.json", SpoolFile.Card)]
    [InlineData("changes.jsonl", SpoolFile.Changes)]
    [InlineData("pauses.jsonl", SpoolFile.Pauses)]
    [InlineData("loopback.blocks", SpoolFile.Blocks)]
    [InlineData("microphone.blocks", SpoolFile.Blocks)]
    [InlineData("audio.wav", SpoolFile.Poured)]
    [InlineData("loopback.wav", SpoolFile.Poured)]
    [InlineData("microphone.wav", SpoolFile.Poured)]
    [InlineData("capture.mark", SpoolFile.Mark)]
    [InlineData("reading.mark", SpoolFile.Mark)]
    [InlineData("saving.mark", SpoolFile.Mark)]
    public void Every_file_a_recording_writes_is_named_for_what_it_is(string name, SpoolFile what) =>
        RecordingFiles.WhatIsInASpoolFolder(name).ShouldBe(what);

    [Fact]
    public void The_recording_is_named_before_the_extension_it_shares_with_the_playback_files() =>
        RecordingFiles.WhatIsInASpoolFolder(RecordingFiles.Recording).ShouldBe(SpoolFile.Poured);

    [Theory]
    [InlineData("deepgram.json")]
    [InlineData("transcript.md")]
    [InlineData("utterances.jsonl")]
    [InlineData("summary.md")]
    [InlineData("notes.txt")]
    [InlineData("README")]
    public void A_name_no_recording_writes_is_not_one_of_its_files(string name) =>
        RecordingFiles.WhatIsInASpoolFolder(name).ShouldBe(SpoolFile.Unknown);

    [Theory]
    [InlineData("SAVING.MARK", SpoolFile.Mark)]
    [InlineData("Loopback.Blocks", SpoolFile.Blocks)]
    [InlineData("Audio.WAV", SpoolFile.Poured)]
    [InlineData("Manifest.JSON", SpoolFile.Card)]
    [InlineData("Changes.JSONL", SpoolFile.Changes)]
    [InlineData("Pauses.JSONL", SpoolFile.Pauses)]
    public void Case_is_not_what_tells_two_of_these_apart(string name, SpoolFile what) =>
        RecordingFiles.WhatIsInASpoolFolder(name).ShouldBe(what);

    [Fact]
    public void A_write_that_never_finished_is_not_a_file_a_recording_left() =>
        RecordingFiles
            .WhatIsInASpoolFolder(RecordingFiles.Recording + RecordingFiles.UnfinishedSuffix)
            .ShouldBe(SpoolFile.Unknown);

    [Fact]
    public void The_meetings_copy_and_the_spools_copy_of_one_name_answer_opposite_ways()
    {
        RecordingFiles.WhatIsInASpoolFolder(RecordingFiles.Recording).ShouldBe(SpoolFile.Poured);
        ArtifactKind.Audio.OriginOf().ShouldBe(ArtifactOrigin.Source);
    }

    [Fact]
    public void Nothing_is_not_a_file_name()
    {
        Should.Throw<ArgumentException>(() => RecordingFiles.WhatIsInASpoolFolder(null!));
        Should.Throw<ArgumentException>(() => RecordingFiles.WhatIsInASpoolFolder("  "));
    }
}
