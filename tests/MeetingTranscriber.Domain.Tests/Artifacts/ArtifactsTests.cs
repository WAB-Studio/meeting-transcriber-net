using MeetingTranscriber.Domain.Artifacts;

namespace MeetingTranscriber.Domain.Tests.Artifacts;

public class ArtifactsTests
{
    [Fact]
    public void Every_kind_of_artifact_has_an_answer_to_both()
    {
        foreach (var kind in Enum.GetValues<ArtifactKind>())
        {
            Should.NotThrow(() => kind.OriginOf(), $"{kind} is on neither side of the source line.");
            Should.NotThrow(() => kind.MayBeReplaced(), $"{kind} does not say whether it may be written again.");
        }
    }

    [Theory]
    [InlineData(ArtifactKind.SpoolBlock, ArtifactOrigin.Source)]
    [InlineData(ArtifactKind.Audio, ArtifactOrigin.Source)]
    [InlineData(ArtifactKind.DeepgramResponse, ArtifactOrigin.Source)]
    [InlineData(ArtifactKind.Extraction, ArtifactOrigin.Source)]
    [InlineData(ArtifactKind.Manifest, ArtifactOrigin.Source)]
    [InlineData(ArtifactKind.Transcript, ArtifactOrigin.Derived)]
    [InlineData(ArtifactKind.Utterances, ArtifactOrigin.Derived)]
    [InlineData(ArtifactKind.Summary, ArtifactOrigin.Derived)]
    public void Which_side_of_the_source_line_each_kind_is_on(ArtifactKind kind, ArtifactOrigin origin) =>
        kind.OriginOf().ShouldBe(origin);

    [Theory]
    [InlineData(ArtifactKind.SpoolBlock, false)]
    [InlineData(ArtifactKind.Audio, false)]
    [InlineData(ArtifactKind.DeepgramResponse, false)]
    [InlineData(ArtifactKind.Extraction, false)]
    [InlineData(ArtifactKind.Manifest, true)]
    [InlineData(ArtifactKind.Transcript, true)]
    [InlineData(ArtifactKind.Utterances, true)]
    [InlineData(ArtifactKind.Summary, true)]
    public void Which_kinds_a_second_write_may_replace(ArtifactKind kind, bool replaceable) =>
        kind.MayBeReplaced().ShouldBe(replaceable);

    [Fact]
    public void The_manifest_is_the_only_source_a_second_write_may_replace() =>
        Enum.GetValues<ArtifactKind>()
            .Where(kind => kind.OriginOf() is ArtifactOrigin.Source && kind.MayBeReplaced())
            .ShouldBe([ArtifactKind.Manifest]);
}
