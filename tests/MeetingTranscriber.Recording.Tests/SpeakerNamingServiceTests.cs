using MeetingTranscriber.Recording.Editing;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;

namespace MeetingTranscriber.Recording.Tests;

public class SpeakerNamingServiceTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    [Fact]
    public void Naming_a_voice_reaches_the_transcript_and_leaves_every_source_alone()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);

        string responseSha;
        List<string> texts;
        using (var context = corpus.OpenMigrated())
        {
            responseSha = CorpusFiles.Sha256Of(CorpusFiles.Locate(
                corpus.Root,
                context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse).RelativePath));
            texts = [.. context.Utterances.Where(turn => turn.MeetingId == meeting)
                .OrderBy(turn => turn.Ordinal)
                .Select(turn => turn.Text)];
        }

        var somebody = Added(corpus, "Renata");

        var changed = new SpeakerNamingService(TimeProvider.System).Save(
            corpus.Root, meeting, [new SpeakerChoice(label, somebody)]);

        changed.ShouldBe(1);

        using var reading = corpus.OpenMigrated();
        var transcript = reading.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.Transcript);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript.RelativePath).FullName)
            .ShouldContain("## Renata");

        var response = reading.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, response.RelativePath)).ShouldBe(responseSha);

        reading.Utterances.Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Text)
            .ShouldBe(texts);
    }

    [Fact]
    public void A_render_that_is_refused_takes_the_names_back_with_it()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        var somebody = Added(corpus, "Renata");

        using (var context = corpus.OpenMigrated())
        {
            var response = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
            File.Delete(CorpusFiles.Locate(corpus.Root, response.RelativePath).FullName);
        }

        Should.Throw<RenderException>(() => new SpeakerNamingService(TimeProvider.System).Save(
            corpus.Root, meeting, [new SpeakerChoice(label, somebody)]));

        using var reading = corpus.OpenMigrated();
        reading.SpeakerAssignments.ShouldBeEmpty();
    }

    [Fact]
    public void Saving_what_is_already_there_renders_nothing()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out var label);
        var somebody = Added(corpus, "Renata");
        new SpeakerNamingService(TimeProvider.System).Save(corpus.Root, meeting, [new SpeakerChoice(label, somebody)]);

        using (var context = corpus.OpenMigrated())
        {
            var response = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
            File.Delete(CorpusFiles.Locate(corpus.Root, response.RelativePath).FullName);
        }

        var changed = new SpeakerNamingService(TimeProvider.System).Save(
            corpus.Root, meeting, [new SpeakerChoice(label, somebody)]);

        changed.ShouldBe(0);
    }

    private static Guid Added(TemporaryCorpus corpus, string displayName)
    {
        using var context = corpus.OpenMigrated();
        return new TestCorpusEditor(context, When).Add(displayName).Id;
    }
}
