using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Recording.Editing;

namespace MeetingTranscriber.Recording.Tests;

public class CorrectionServiceTests
{
    private static readonly UtcTimestamp When = UtcTimestamp.Parse("2026-09-25T09:00:00.000Z");

    [Fact]
    public void A_word_corrected_everywhere_reaches_every_transcript_that_says_it_and_no_stored_turn()
    {
        using var corpus = new TemporaryCorpus();
        var first = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        var second = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        string word;
        string[] turnsBefore;
        string[] responsesBefore;

        using (var context = corpus.OpenMigrated())
        {
            word = FirstWord(context, first);
            turnsBefore = TurnTexts(context);
            responsesBefore = ResponseHashes(context, corpus.Root);
        }

        var corrected = new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word], under: null);

        corrected.Rendered.ShouldBe([first, second], ignoreOrder: true);

        using var reading = corpus.OpenMigrated();
        Transcript(reading, corpus.Root, first).ShouldContain("Corregida");
        Transcript(reading, corpus.Root, second).ShouldContain("Corregida");
        TurnTexts(reading).ShouldBe(turnsBefore);
        ResponseHashes(reading, corpus.Root).ShouldBe(responsesBefore);
    }

    [Fact]
    public void A_word_corrected_under_one_node_reaches_only_the_meetings_filed_there()
    {
        using var corpus = new TemporaryCorpus();
        var onA = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        var underA = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        var onB = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        var unfiled = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        Guid a;
        string word;

        using (var context = corpus.OpenMigrated())
        {
            var human = new TestCorpusEditor(context, When);
            var organizationA = human.Root(NodeKind.Organization, "A");
            var project = human.Under(organizationA, NodeKind.Initiative, "Proyecto");
            var organizationB = human.Root(NodeKind.Organization, "B");
            human.Link(onA, organizationA, MeetingNodeRole.WorkOf);
            human.Link(underA, project, MeetingNodeRole.WorkOf);
            human.Link(onB, organizationB, MeetingNodeRole.WorkOf);
            a = organizationA.Id;
            word = FirstWord(context, onA);
        }

        new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word], a);

        using (var reading = corpus.OpenMigrated())
        {
            Transcript(reading, corpus.Root, onA).ShouldContain("Corregida");
            Transcript(reading, corpus.Root, underA).ShouldContain("Corregida");
            Transcript(reading, corpus.Root, onB).ShouldNotContain("Corregida");
            Transcript(reading, corpus.Root, unfiled).ShouldNotContain("Corregida");
        }

        new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word], under: null);

        using var again = corpus.OpenMigrated();
        Transcript(again, corpus.Root, unfiled).ShouldContain("Corregida");
        Transcript(again, corpus.Root, onB).ShouldContain("Corregida");
    }

    [Fact]
    public void What_is_corrected_is_matched_whatever_its_case()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        string word;

        using (var context = corpus.OpenMigrated())
        {
            word = FirstWord(context, meeting);
        }

        new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word.ToUpperInvariant()], under: null);

        using var reading = corpus.OpenMigrated();
        Transcript(reading, corpus.Root, meeting).ShouldContain("Corregida");
        reading.TerminologyCorrections.Single().MatchMode.ShouldBe(TerminologyMatchMode.IgnoreCase);
    }

    [Fact]
    public void A_form_that_differs_from_the_right_word_by_case_alone_is_saved()
    {
        using var corpus = new TemporaryCorpus();
        ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);

        var corrected = new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Deepgram", ["deepgram", "Deepgram"], under: null);

        corrected.Saved.Select(saved => saved.WrongText).ShouldBe(["deepgram"]);
    }

    [Fact]
    public void A_form_already_corrected_in_that_place_is_replaced_and_not_added_twice()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        string word;

        using (var context = corpus.OpenMigrated())
        {
            word = FirstWord(context, meeting);
        }

        new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Primera", [word], under: null);
        new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Segunda", [word.ToUpperInvariant()], under: null);

        using var reading = corpus.OpenMigrated();
        reading.TerminologyCorrections.Single().CorrectText.ShouldBe("Segunda");
        Transcript(reading, corpus.Root, meeting).ShouldContain("Segunda");
        Transcript(reading, corpus.Root, meeting).ShouldNotContain("Primera");
    }

    [Fact]
    public void A_meeting_that_does_not_say_the_word_is_not_rendered_again()
    {
        using var corpus = new TemporaryCorpus();
        var says = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        var silent = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        string word;
        string shaBefore;

        using (var context = corpus.OpenMigrated())
        {
            word = FirstWord(context, says);

            foreach (var turn in context.Utterances.Where(turn => turn.MeetingId == silent))
            {
                turn.Text = "nada de eso";
            }

            context.SaveChanges();
            shaBefore = context.Artifacts.Single(
                artifact => artifact.MeetingId == silent && artifact.Kind == ArtifactKind.Transcript).Sha256;
        }

        var corrected = new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word], under: null);

        corrected.Rendered.ShouldBe([says]);

        using var reading = corpus.OpenMigrated();
        reading.Artifacts.Single(
            artifact => artifact.MeetingId == silent && artifact.Kind == ArtifactKind.Transcript)
            .Sha256.ShouldBe(shaBefore);
    }

    [Fact]
    public void A_render_that_is_refused_leaves_the_correction_standing_and_names_the_meeting()
    {
        using var corpus = new TemporaryCorpus();
        var meeting = ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);
        string word;

        using (var context = corpus.OpenMigrated())
        {
            word = FirstWord(context, meeting);
            var response = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
            File.Delete(CorpusFiles.Locate(corpus.Root, response.RelativePath).FullName);
        }

        var thrown = Should.Throw<RenderException>(
            () => new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Corregida", [word], under: null));
        thrown.Message.ShouldContain(meeting.ToString());
        thrown.Meetings.ShouldBe([meeting]);

        using var reading = corpus.OpenMigrated();
        reading.TerminologyCorrections.Single().CorrectText.ShouldBe("Corregida");
    }

    [Fact]
    public void A_screen_defect_is_refused_before_anything_is_written()
    {
        using var corpus = new TemporaryCorpus();
        ARenderedVoiceMeeting.RenderedIn(corpus, When, out _);

        Should.Throw<ArgumentException>(
            () => new CorrectionService(TimeProvider.System).Correct(corpus.Root, " ", ["hola"], under: null));
        Should.Throw<ArgumentException>(
            () => new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Hola", [], under: null));
        Should.Throw<ArgumentException>(
            () => new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Hola", ["hola", " "], under: null));
        Should.Throw<ArgumentException>(
            () => new CorrectionService(TimeProvider.System).Correct(corpus.Root, "Hola", ["hola"], Guid.NewGuid()));

        using var reading = corpus.OpenMigrated();
        reading.TerminologyCorrections.ShouldBeEmpty();
    }

    private static string FirstWord(CorpusDbContext context, Guid meeting) => Spellings.WordsOf(
        context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Text)
            .First())[0].ToLowerInvariant();

    private static string[] TurnTexts(CorpusDbContext context) => context.Utterances
        .OrderBy(turn => turn.MeetingId)
        .ThenBy(turn => turn.Ordinal)
        .Select(turn => turn.Text)
        .ToArray();

    private static string[] ResponseHashes(CorpusDbContext context, DirectoryInfo root) => context.Artifacts
        .Where(artifact => artifact.Kind == ArtifactKind.DeepgramResponse)
        .OrderBy(artifact => artifact.MeetingId)
        .ToArray()
        .Select(artifact => CorpusFiles.Sha256Of(CorpusFiles.Locate(root, artifact.RelativePath)))
        .ToArray();

    private static string Transcript(CorpusDbContext context, DirectoryInfo root, Guid meeting)
    {
        var transcript = context.Artifacts.Single(
            artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.Transcript);

        return File.ReadAllText(CorpusFiles.Locate(root, transcript.RelativePath).FullName);
    }
}
