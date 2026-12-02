using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Progress;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Deepgram;
using MeetingTranscriber.Processing.Intake;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Processing.Tests.Deepgram;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Tests.Rendering;

public class MeetingRendererTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_meeting_renders_its_turns_its_transcript_and_its_jsonl()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);

        var rendered = MeetingRenderer.Render(context, meeting, When);

        rendered.Turns.ShouldBeGreaterThan(0);
        context.Utterances.Count(turn => turn.MeetingId == meeting).ShouldBe(rendered.Turns);

        rendered.Transcript.Kind.ShouldBe(ArtifactKind.Transcript);
        rendered.Transcript.Origin.ShouldBe(ArtifactOrigin.Derived);
        rendered.Utterances.Kind.ShouldBe(ArtifactKind.Utterances);
        CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, rendered.Utterances.RelativePath).Exists.ShouldBeTrue();

        File.ReadAllLines(CorpusFiles.Locate(corpus.Root, rendered.Utterances.RelativePath).FullName)
            .Length.ShouldBe(rendered.Turns);
    }

    [Fact]
    public void The_stored_turns_are_the_positions_a_citation_anchors_on()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);

        MeetingRenderer.Render(context, meeting, When);

        var ordinals = context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Ordinal)
            .ToArray();

        ordinals.ShouldBe([.. Enumerable.Range(0, ordinals.Length)]);
    }

    [Fact]
    public void Rendering_again_leaves_the_sources_alone_and_produces_the_same_files()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);

        var first = MeetingRenderer.Render(context, meeting, When);
        var response = context.Artifacts.Single(artifact => artifact.Kind == ArtifactKind.DeepgramResponse);
        var responseSha = CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, response.RelativePath));

        var second = MeetingRenderer.Render(context, meeting, When + Duration.FromMilliseconds(60_000));

        second.Transcript.Sha256.ShouldBe(first.Transcript.Sha256);
        second.Utterances.Sha256.ShouldBe(first.Utterances.Sha256);
        second.Turns.ShouldBe(first.Turns);

        context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.Transcript).ShouldBe(1);
        context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.Utterances).ShouldBe(1);
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, response.RelativePath)).ShouldBe(responseSha);
        context.Utterances.Count(turn => turn.MeetingId == meeting).ShouldBe(first.Turns);
    }

    [Fact]
    public void A_name_and_a_correction_reach_the_transcript_and_not_the_stored_turns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);

        var spoken = context.Utterances.First(turn => turn.MeetingId == meeting);
        var word = spoken.Text.Split(' ')[0];
        var human = new TestCorpusEditor(context, TimeProvider.System);
        var somebody = human.Add("Renata");
        human.Assign(meeting, spoken.SpeakerLabel, somebody);
        human.Correct(word, "CORREGIDO");

        var rendered = MeetingRenderer.Render(context, meeting, When);
        var markdown = File.ReadAllText(
            CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName);

        markdown.ShouldContain("## Renata");
        markdown.ShouldContain("CORREGIDO");

        context.Utterances.First(turn => turn.MeetingId == meeting).Text.ShouldBe(spoken.Text);
        context.Utterances.ShouldAllBe(turn => !turn.Text.Contains("CORREGIDO"));
    }

    [Fact]
    public void What_a_screen_reads_carries_the_corrections_the_render_carries()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);

        var turns = context.Utterances.Where(turn => turn.MeetingId == meeting).OrderBy(turn => turn.Ordinal).ToList();
        var everywhere = turns[0].Text.Split(' ')[0];
        var underANode = turns.SelectMany(turn => turn.Text.Split(' ')).First(word => word != everywhere);

        var human = new TestCorpusEditor(context, TimeProvider.System);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        human.Link(meeting, techsed, MeetingNodeRole.WorkOf);
        human.Correct(everywhere, "EN TODAS PARTES");
        human.Correct(underANode, "BAJO UN NODO", under: techsed);

        var read = MeetingRenderer.AsRead(context, meeting);
        var rendered = MeetingRenderer.Render(context, meeting, When);

        var jsonl = File.ReadAllLines(CorpusFiles.Locate(corpus.Root, rendered.Utterances.RelativePath).FullName)
            .Select(line => System.Text.Json.JsonDocument.Parse(line).RootElement.GetProperty("text").GetString())
            .ToArray();

        read.Select(turn => turn.Text).ShouldBe(jsonl);
        read[0].Text.ShouldContain("EN TODAS PARTES");
        read.ShouldContain(turn => turn.Text.Contains("BAJO UN NODO", StringComparison.Ordinal));

        context.Utterances.Where(turn => turn.MeetingId == meeting).OrderBy(turn => turn.Ordinal)
            .Select(turn => turn.Text).ToList().ShouldBe([.. turns.Select(turn => turn.Text)]);
        read.Select(turn => turn.SpeakerLabel).ShouldBe([.. turns.Select(turn => turn.SpeakerLabel)]);
    }

    [Fact]
    public void A_meeting_read_marked_says_the_words_AsRead_says()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];
        new TestCorpusEditor(context, TimeProvider.System).Correct(word, "CORREGIDO");

        var marked = MeetingRenderer.AsReadMarked(context, meeting);

        marked.Select(turn => turn.Turn).ShouldBe(MeetingRenderer.AsRead(context, meeting));
        marked.SelectMany(turn => turn.Marks).ShouldNotBeEmpty();
    }

    [Fact]
    public void A_correction_that_reaches_the_meeting_and_changes_nothing_is_not_seen()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];
        var human = new TestCorpusEditor(context, TimeProvider.System);
        human.Correct(word, "CORREGIDO");
        human.Correct("palabraqueningunodijo", "OTRA");

        MeetingRenderer.CorrectionsFor(context, meeting).Count.ShouldBe(2);
        var seen = CorrectionMarks.Seen(MeetingRenderer.AsReadMarked(context, meeting));

        seen.ShouldNotBeEmpty();
        seen.ShouldAllBe(row => row.After == "CORREGIDO");
    }

    [Fact]
    public void What_a_screen_reads_is_every_turn_in_order()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var rendered = MeetingRenderer.Render(context, meeting, When);

        var read = MeetingRenderer.AsRead(context, meeting);

        read.Count.ShouldBe(rendered.Turns);
        read.Select(turn => turn.Ordinal).ShouldBe([.. Enumerable.Range(0, rendered.Turns)]);
    }

    [Fact]
    public void What_a_screen_reads_of_a_meeting_the_corpus_does_not_hold_is_refused_by_name()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<MeetingStageException>(() => MeetingRenderer.AsRead(context, Guid.NewGuid()));
    }

    [Fact]
    public void A_correction_on_an_organization_reaches_a_meeting_under_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        var human = new TestCorpusEditor(context, TimeProvider.System);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        human.Link(meeting, coati, MeetingNodeRole.WorkOf);
        human.Correct(word, "DESDE ARRIBA", under: techsed);

        var rendered = MeetingRenderer.Render(context, meeting, When);

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("DESDE ARRIBA");
    }

    [Fact]
    public void A_correction_under_a_project_wins_over_its_organizations_inside_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        var human = new TestCorpusEditor(context, TimeProvider.System);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        human.Link(meeting, coati, MeetingNodeRole.WorkOf);
        context.TerminologyCorrections.Add(Row(1, word, "DE LA ORGANIZACION", techsed.Id));
        context.TerminologyCorrections.Add(Row(2, word, "DEL PROYECTO", coati.Id));
        context.SaveChanges();

        var rendered = MeetingRenderer.Render(context, meeting, When);

        var transcript = File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName);
        transcript.ShouldContain("DEL PROYECTO");
        transcript.ShouldNotContain("DE LA ORGANIZACION");
    }

    private static TerminologyCorrection Row(int id, string wrong, string right, Guid node) => new()
    {
        Id = new Guid(id, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]),
        NodeId = node,
        WrongText = wrong,
        CorrectText = right,
        MatchMode = TerminologyMatchMode.Exact,
        CreatedAt = UtcTimestamp.From(new DateTimeOffset(2026, 8, 7, 12, 0, 0, TimeSpan.Zero)),
    };

    [Fact]
    public void A_correction_scoped_to_another_meeting_does_not_reach_this_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var elsewhere = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        new TestCorpusEditor(context, TimeProvider.System).Correct(word, "AJENO", meetingId: elsewhere);

        var rendered = MeetingRenderer.Render(context, meeting, When);

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldNotContain("AJENO");
    }

    [Fact]
    public void A_meeting_with_no_response_says_so_rather_than_rendering_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Meeting(context, SourceProfile.Multichannel);

        var refused = Should.Throw<RenderException>(
            () => MeetingRenderer.Render(context, meeting, When));

        refused.Message.ShouldContain(meeting.ToString());
    }

    [Fact]
    public void A_meeting_that_is_not_there_says_so()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.Throw<RenderException>(
            () => MeetingRenderer.Render(context, Guid.NewGuid(), When));
    }

    [Fact]
    public void The_transcript_is_rendered_from_the_newest_version()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Meeting(context, DeepgramFixtures.ProfileOf(DeepgramFixtures.TwoChannelShort));

        DurableArtifact.Write(
            context,
            meeting,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting, ResponseVersions.First),
            When,
            stream =>
            {
                using var response = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelShort));
                response.CopyTo(stream);
            });

        var confirmedEarlier = UtcTimestamp.From(new DateTimeOffset(2026, 3, 3, 9, 0, 0, TimeSpan.Zero));

        DurableArtifact.Write(
            context,
            meeting,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting, ResponseVersions.Named(2)),
            confirmedEarlier,
            stream =>
            {
                using var response = File.OpenRead(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe));
                response.CopyTo(stream);
            });

        MeetingRenderer.Render(context, meeting, When);

        var expected = MeetingTranscriber.Domain.Knowledge.Turns.Group(DeepgramTranscriptParser.ParseFile(
            DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe),
            DeepgramFixtures.ProfileOf(DeepgramFixtures.TwoChannelOneVoiceMe)).Segments);

        var stored = context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .AsEnumerable()
            .Select(turn => new Turn(
                turn.Ordinal, turn.Start, turn.End, turn.Channel, turn.SpeakerLabel, turn.Text, turn.Confidence))
            .ToArray();

        stored.ShouldBe(expected);
    }

    [Fact]
    public void A_response_whose_name_is_not_in_the_series_stops_the_render()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var had = Turns(context, meeting);
        had.ShouldNotBeEmpty();

        DurableArtifact.Write(
            context,
            meeting,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting, "somebody-elses.json"),
            When,
            stream => stream.Write("{}"u8));

        var refused = Should.Throw<RenderException>(
            () => MeetingRenderer.Render(context, meeting, When));

        refused.Message.ShouldContain("somebody-elses.json");
        Turns(context, meeting).ShouldBe(had);
    }

    [Fact]
    public void A_render_outside_a_transaction_leaves_a_refused_meeting_the_turns_it_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);

        var had = Turns(context, meeting);
        had.ShouldNotBeEmpty();
        context.Database.CurrentTransaction.ShouldBeNull();
        OffTheScale(context, corpus.Root, meeting);

        var refused = Should.Throw<DbUpdateException>(
            () => MeetingRenderer.Render(context, meeting, When));

        refused.InnerException.ShouldNotBeNull().Message.ShouldContain("ck_utterances_confidence");
        Turns(context, meeting).ShouldBe(had);
    }

    [Fact]
    public void Every_kind_of_claim_the_model_hangs_off_a_turn_is_one_the_renderer_asks_about()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var citing = context.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys())
            .Where(key => key.PrincipalEntityType.ClrType == typeof(Utterance))
            .Select(key => key.DeclaringEntityType.GetTableName()!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        citing.ShouldBe(
            ["action_items", "decisions", "open_questions"],
            "MeetingRenderer.Cited asks exactly these what they cite, so a kind it does not ask is "
            + "a claim left pointing at nothing until the rebuild's corpus-wide commit finds it — "
            + "outside every guard, taking the whole run and the report with it.");
    }

    [Fact]
    public void A_render_that_cannot_write_the_second_file_leaves_both_of_them_as_they_were()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var first = MeetingRenderer.Render(context, meeting, When);
        var transcript = CorpusFiles.Locate(corpus.Root, first.Transcript.RelativePath).FullName;
        var utterances = CorpusFiles.Locate(corpus.Root, first.Utterances.RelativePath).FullName;
        var had = (Transcript: File.ReadAllText(transcript), Utterances: File.ReadAllText(utterances));

        Resolved(context, meeting, "ch1:speaker_0", "Renata");

        context.Database.CurrentTransaction.ShouldBeNull();
        using (new FileStream(utterances, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Should.Throw<IOException>(() => MeetingRenderer.Render(context, meeting, When));
        }

        File.ReadAllText(transcript).ShouldBe(had.Transcript);
        File.ReadAllText(utterances).ShouldBe(had.Utterances);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();

        had.Transcript.ShouldNotContain("Renata");
        MeetingRenderer.Render(context, meeting, When);
        File.ReadAllText(transcript).ShouldContain("Renata");
    }

    [Fact]
    public void A_render_names_the_response_its_turns_were_projected_from()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        WithAudio(context, meeting);

        MeetingRenderer.Render(context, meeting, When);

        var received = MeetingIntake.ReceiveAgainInto(
            context,
            meeting,
            new FileInfo(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe)),
            When + Duration.FromSeconds(1));

        new MeetingRepository(context, TimeProvider.System).TranscribedFrom(meeting)
            .ShouldBe(received.Response.Sha256);
    }

    [Fact]
    public void A_render_refused_while_its_turns_are_swapped_leaves_the_meeting_naming_the_response_it_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);

        MeetingRenderer.Render(context, meeting, When);
        var firstSha = new MeetingRepository(context, TimeProvider.System).TranscribedFrom(meeting);

        var second = CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(meeting, ResponseVersions.Named(2)));
        File.Copy(DeepgramFixtures.PathOf(DeepgramFixtures.TwoChannelOneVoiceMe), second.FullName);
        context.Artifacts.Add(new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.DeepgramResponse,
            Origin = ArtifactKind.DeepgramResponse.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, ResponseVersions.Named(2)),
            ByteSize = second.Length,
            Sha256 = CorpusFiles.Sha256Of(second),
            ConfirmedAt = When,
        });
        context.SaveChanges();

        Sql.Execute(
            context,
            "CREATE TRIGGER refuse_every_insert BEFORE INSERT ON utterances "
            + "BEGIN SELECT RAISE(ABORT, 'refused for this test'); END;");

        Should.Throw<Exception>(() => MeetingRenderer.Render(context, meeting, When + Duration.FromSeconds(1)));

        using var reopened = corpus.Open();
        new MeetingRepository(reopened, TimeProvider.System).TranscribedFrom(meeting).ShouldBe(firstSha);
    }

    private static List<string> Turns(CorpusDbContext context, Guid meeting) =>
    [
        .. context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .AsEnumerable()
            .Select(turn => $"{turn.Ordinal}|{turn.SpeakerLabel}|{turn.Confidence}|{turn.Text}"),
    ];

    private static void OffTheScale(CorpusDbContext context, DirectoryInfo root, Guid meeting)
    {
        var filed = context.Artifacts.Single(artifact =>
            artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.DeepgramResponse);
        var path = CorpusFiles.Locate(root, filed.RelativePath).FullName;

        File.WriteAllText(
            path, CorruptedResponses.WithConfidenceOffTheScale(File.ReadAllText(path)));
    }

    [Fact]
    public void The_microphones_own_voice_reads_as_whoever_said_they_are_using_this()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var ada = new TestCorpusEditor(context, When).SetMe("Ada");

        var rendered = MeetingRenderer.Render(context, meeting, When);

        var settled = context.SpeakerAssignments.Single();
        settled.SpeakerLabel.ShouldBe("ch1:speaker_0");
        settled.PersonId.ShouldBe(ada.Id);
        settled.AssignedBy.ShouldBe(SpeakerAssignmentSource.Channel);

        var transcript = File.ReadAllText(
            CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName);

        transcript.ShouldContain("## Ada — ");
        transcript.ShouldNotContain("ch1:speaker_0");
        transcript.ShouldContain("## ch0:speaker_0 — ");
    }

    [Fact]
    public void A_meeting_rendered_before_anybody_said_who_is_using_this_names_nobody()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);

        var rendered = MeetingRenderer.Render(context, meeting, When);

        context.SpeakerAssignments.ShouldBeEmpty();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("## ch1:speaker_0 — ");
    }

    [Fact]
    public void Rendering_again_after_the_answer_arrives_names_a_meeting_that_had_nobody()
    {
        using var corpus = new TemporaryCorpus();
        Guid meeting;

        using (var filing = corpus.OpenMigrated())
        {
            meeting = Recorded(filing, corpus.Root);
            MeetingRenderer.Render(filing, meeting, When);
            filing.SpeakerAssignments.ShouldBeEmpty();
        }

        using (var answering = corpus.OpenMigrated())
        {
            new TestCorpusEditor(answering, When).SetMe("Ada");
        }

        using var rendering = corpus.OpenMigrated();
        var rendered = MeetingRenderer.Render(rendering, meeting, When);

        rendering.SpeakerAssignments.Single().SpeakerLabel.ShouldBe("ch1:speaker_0");
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("## Ada — ");
    }

    [Fact]
    public void What_the_microphone_would_settle_never_overrules_what_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        new TestCorpusEditor(context, When).SetMe("Ada");
        Resolved(context, meeting, "ch1:speaker_0", "Jo");

        var rendered = MeetingRenderer.Render(context, meeting, When);

        context.SpeakerAssignments.Single().AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("## Jo — ");
    }

    [Fact]
    public void Rendering_a_meeting_into_new_labels_leaves_no_assignment_pointing_at_a_label_that_is_gone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var carried = SpeakerLabels.For(AudioChannel.Microphone, speaker: 0);
        var stranded = SpeakerLabels.For(AudioChannel.Loopback, speaker: 7);

        Resolved(context, meeting, carried, "Jo");
        Resolved(context, meeting, stranded, "Renata");

        MeetingRenderer.Render(context, meeting, When);

        var labels = Turns(context, meeting)
            .Select(turn => turn.Split('|')[1])
            .ToHashSet(StringComparer.Ordinal);

        labels.ShouldContain(carried);
        labels.ShouldNotContain(stranded);
        context.SpeakerAssignments.AsNoTracking()
            .Select(row => row.SpeakerLabel)
            .ToList()
            .ShouldBe([carried]);
    }

    [Fact]
    public void A_render_that_was_refused_leaves_every_assignment_where_it_was()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        Resolved(context, meeting, SpeakerLabels.For(AudioChannel.Loopback, speaker: 7), "Renata");

        var had = Voices(context);
        had.ShouldNotBeEmpty();
        OffTheScale(context, corpus.Root, meeting);

        Should.Throw<DbUpdateException>(() => MeetingRenderer.Render(context, meeting, When));

        Voices(context).ShouldBe(had);
    }

    private static List<string> Voices(CorpusDbContext context) =>
    [
        .. context.SpeakerAssignments.AsNoTracking()
            .OrderBy(row => row.SpeakerLabel)
            .AsEnumerable()
            .Select(row => $"{row.MeetingId}|{row.SpeakerLabel}|{row.PersonId}|{row.AssignedBy}"),
    ];

    private static void Resolved(CorpusDbContext context, Guid meeting, string label, string name)
    {
        var person = new Person
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            CreatedAt = When,
            UpdatedAt = When,
        };
        context.People.Add(person);
        context.SpeakerAssignments.Add(new SpeakerAssignment
        {
            MeetingId = meeting,
            SpeakerLabel = label,
            PersonId = person.Id,
            AssignedBy = SpeakerAssignmentSource.Person,
            AssignedAt = When,
        });
        context.SaveChanges();
    }

    private static void WithAudio(CorpusDbContext context, Guid meeting)
    {
        context.Artifacts.Add(new Artifact
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            Kind = ArtifactKind.Audio,
            Origin = ArtifactKind.Audio.OriginOf(),
            RelativePath = CorpusFiles.PathFor(meeting, "audio.wav"),
            ByteSize = 4,
            Sha256 = new string('a', 64),
            ConfirmedAt = When,
        });
        context.SaveChanges();
    }

    private static Guid Recorded(
        CorpusDbContext context,
        DirectoryInfo root,
        string fixture = DeepgramFixtures.TwoChannelOneVoiceMe)
    {
        var meeting = Meeting(context, DeepgramFixtures.ProfileOf(fixture));

        DurableArtifact.Write(
            context,
            meeting,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting, "deepgram.json"),
            When,
            stream =>
            {
                using var response = File.OpenRead(DeepgramFixtures.PathOf(fixture));
                response.CopyTo(stream);
            });

        return meeting;
    }

    private static Guid Meeting(CorpusDbContext context, SourceProfile profile)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            StartedAt = When,
            SourceProfile = profile,
            Language = "es",
            CreatedAt = When,
            UpdatedAt = When,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();
        return meeting.Id;
    }
}
