using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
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

/// <summary>
/// Everything derived from a meeting's paid response, end to end against a committed fixture: the
/// turns a citation anchors on, and the two files on disk.
/// </summary>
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

        // One line of jsonl per turn, and per stored row.
        File.ReadAllLines(CorpusFiles.Locate(corpus.Root, rendered.Utterances.RelativePath).FullName)
            .Length.ShouldBe(rendered.Turns);
    }

    /// <summary>
    /// The turns are numbered from zero with no gaps, because the number is what a citation points
    /// at rather than a label on a list.
    /// </summary>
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

    /// <summary>
    /// The whole done condition of the task: running it again touches no source and lands the same
    /// bytes. The response is checked by its hash rather than its timestamp — a source is never
    /// rewritten, and this is the test that would notice if it were.
    /// </summary>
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

        // A derivative is replaced and stays one row, and the source is exactly as it was.
        context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.Transcript).ShouldBe(1);
        context.Artifacts.Count(artifact => artifact.Kind == ArtifactKind.Utterances).ShouldBe(1);
        CorpusFiles.Sha256Of(CorpusFiles.Locate(corpus.Root, response.RelativePath)).ShouldBe(responseSha);
        context.Utterances.Count(turn => turn.MeetingId == meeting).ShouldBe(first.Turns);
    }

    /// <summary>
    /// The human layer reaches the rendered files and never the stored turns. A name resolved today
    /// changes today's transcript of a meeting recorded last year, and the row a claim is checked
    /// against still holds what the provider said.
    /// </summary>
    [Fact]
    public void A_name_and_a_correction_reach_the_transcript_and_not_the_stored_turns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);

        var spoken = context.Utterances.First(turn => turn.MeetingId == meeting);
        var word = spoken.Text.Split(' ')[0];
        var human = new CorpusEditor(context, TimeProvider.System);
        var somebody = human.Add("Renata");
        human.Assign(meeting, spoken.SpeakerLabel, somebody);
        human.Correct(word, "CORREGIDO");

        var rendered = MeetingRenderer.Render(context, meeting, When);
        var markdown = File.ReadAllText(
            CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName);

        markdown.ShouldContain("## Renata");
        markdown.ShouldContain("CORREGIDO");

        // The evidence is untouched: the row still says what the provider returned.
        context.Utterances.First(turn => turn.MeetingId == meeting).Text.ShouldBe(spoken.Text);
        context.Utterances.ShouldAllBe(turn => !turn.Text.Contains("CORREGIDO"));
    }

    /// <summary>
    /// What a screen reads is what <c>utterances.jsonl</c> says, turn by turn: a correction
    /// everywhere and one under a node both reach it, and the stored rows are left as the provider
    /// returned them.
    /// </summary>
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

        var human = new CorpusEditor(context, TimeProvider.System);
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

        // Stored words untouched, labels unchanged.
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
        new CorpusEditor(context, TimeProvider.System).Correct(word, "CORREGIDO");

        var marked = MeetingRenderer.AsReadMarked(context, meeting);

        marked.Select(turn => turn.Turn).ShouldBe(MeetingRenderer.AsRead(context, meeting));
        marked.SelectMany(turn => turn.Marks).ShouldNotBeEmpty();
    }

    /// <summary>
    /// The list on the screen is what corrected this transcript. A correction whose scope reaches the
    /// meeting and whose wrong text is nowhere in it is in <c>CorrectionsReaching</c> and is not
    /// there.
    /// </summary>
    [Fact]
    public void A_correction_that_reaches_the_meeting_and_changes_nothing_is_not_seen()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];
        var human = new CorpusEditor(context, TimeProvider.System);
        human.Correct(word, "CORREGIDO");
        human.Correct("palabraqueningunodijo", "OTRA");

        MeetingRenderer.CorrectionsReaching(context, meeting).Count.ShouldBe(2);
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

    /// <summary>
    /// A correction written against an organization reaches a meeting hanging off a project inside
    /// it. Upwards through the tree, which is the direction that needs saying out loud.
    /// </summary>
    [Fact]
    public void A_correction_on_an_organization_reaches_a_meeting_under_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        var human = new CorpusEditor(context, TimeProvider.System);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var coati = human.Under(techsed, NodeKind.Initiative, "Coati");
        human.Link(meeting, coati, MeetingNodeRole.WorkOf);
        human.Correct(word, "DESDE ARRIBA", under: techsed);

        var rendered = MeetingRenderer.Render(context, meeting, When);

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("DESDE ARRIBA");
    }

    /// <summary>
    /// Of two corrections of one word the project's is the more specific inside the project, so it
    /// wins over its organization's. Both are added as rows with fixed ids, the organization's the
    /// smaller: <c>CorpusEditor.Correct</c> mints random ones, which would pass half the time without
    /// the depth reaching the renderer.
    /// </summary>
    [Fact]
    public void A_correction_under_a_project_wins_over_its_organizations_inside_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        var human = new CorpusEditor(context, TimeProvider.System);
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

    /// <summary>
    /// A correction scoped to another meeting is another meeting's. Without the scope check every
    /// correction anybody ever wrote would apply to everything.
    /// </summary>
    [Fact]
    public void A_correction_scoped_to_another_meeting_does_not_reach_this_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var elsewhere = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        MeetingRenderer.Render(context, meeting, When);
        var word = context.Utterances.First(turn => turn.MeetingId == meeting).Text.Split(' ')[0];

        new CorpusEditor(context, TimeProvider.System).Correct(word, "AJENO", meetingId: elsewhere);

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

    /// <summary>
    /// The response's version, and not which row is newest by <c>ConfirmedAt</c>, decides which one
    /// a meeting renders from. <c>ConfirmedAt</c> moves on every put-back and the name does not.
    /// </summary>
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

        // Confirmed well before the first version, so a pick that ranked on ConfirmedAt would
        // choose the first — and this is what proves the version is what decides it instead.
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

    /// <summary>
    /// A response row this corpus never named by <see cref="ResponseVersions"/>'s rule stops a
    /// render cold, rather than being ranked around.
    /// </summary>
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

    /// <summary>
    /// A render nobody wrapped in a transaction leaves a meeting the turns it already had when the
    /// corpus refuses the new ones.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is <c>render</c> from the command line, and a filing through <c>MeetingIntake</c>: both
    /// call in with no transaction open, so dropping the turns and saving the new ones are two
    /// separately committed statements and a refusal in between is not something any caller can
    /// undo. A rebuild is what somebody runs over a corpus and a single render is what they run
    /// over one meeting, so the promise cannot hold only on the first.
    /// </para>
    /// <para>
    /// Rendered once first, because a meeting with no turns has nothing to lose and the state worth
    /// probing is the second render of a meeting that has them. The response is then swapped
    /// underneath for one whose confidences <c>ck_utterances_confidence</c> refuses: the parser
    /// carries that number exactly as sent, so it is the one refusal that arrives from inside the
    /// save with the meeting's turns already staged.
    /// </para>
    /// <para>
    /// Named down to that constraint rather than left at <c>Should.Throw&lt;Exception&gt;</c>, which
    /// any refusal satisfies. The point of this probe is the window between the delete and the save,
    /// and a refusal that started arriving earlier — the response file gone, the parser stopping —
    /// would keep it green while never reaching that window at all, since a render refused before
    /// the delete leaves the turns alone for free. So it is a <c>DbUpdateException</c> naming the
    /// check the corpus refused on, which is the only way in.
    /// </para>
    /// </remarks>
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

    /// <summary>
    /// Every kind of row the model hangs off a turn is one <c>MeetingRenderer.Cited</c> asks about
    /// before it replaces that meeting's turns.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Read off the model rather than off the schema, for the reason
    /// <c>ExtractionPositionTests</c> gives about its own closed set: what makes a row one of these
    /// is a decision somebody takes in the domain, and the mapping is where it lands.
    /// </para>
    /// <para>
    /// It is a test rather than a comment because drift here is silent and expensive. A fourth
    /// projection carrying evidence, not added to <c>Cited</c>, compiles and passes everything: its
    /// dangling citation is then found where it used to be found, at the rebuild's corpus-wide
    /// commit, outside every per-meeting guard — taking every meeting the run had rebuilt and the
    /// report naming the one it could not. A silent regression to the whole-run cost is the worst
    /// shape drift could take, so the set is held rather than described.
    /// </para>
    /// </remarks>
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

    /// <summary>
    /// A render that cannot write the second file leaves both of the meeting's files as they were,
    /// with nobody holding a transaction over it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The caller with none of its own is <c>render</c> from the command line and the catch-up that
    /// produces what a meeting is owed. Until the pair was staged whole this render opened a
    /// transaction of its own here, and that never made the two files either-or: the transcript's
    /// file had moved and its row had been saved before the jsonl was written anywhere, so a
    /// refusal between them left one file of each generation whether or not a transaction was open.
    /// Rolling it back would not have helped and is the one thing the corpus may not do, because the
    /// row would go back under a file that has already moved.
    /// </para>
    /// <para>
    /// A resolved speaker is what tells the two renders apart: it reaches <c>transcript.md</c>,
    /// which is a person's file, and deliberately not the jsonl, which stays comparable to the raw
    /// response. So the assertion is not that nothing happened — it is that the transcript is still
    /// the one the jsonl beside it belongs to.
    /// </para>
    /// </remarks>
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
            // The filesystem's own refusal, unwrapped: what asks whether the jsonl can be taken is
            // the rename the replace would have done, so what comes back is what that rename said.
            Should.Throw<IOException>(() => MeetingRenderer.Render(context, meeting, When));
        }

        File.ReadAllText(transcript).ShouldBe(had.Transcript);
        File.ReadAllText(utterances).ShouldBe(had.Utterances);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();

        // And the name the refused render would have written is one that would have shown, so the
        // two readings above are of two generations rather than of one twice.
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

        // Put a second response in place by hand — not through ReceiveAgainInto, whose own render
        // would meet the trigger below first — the way MeetingRepositoryTests adds one.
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

    /// <summary>Every turn of one meeting as text, for comparing a render against the one before.</summary>
    private static List<string> Turns(CorpusDbContext context, Guid meeting) =>
    [
        .. context.Utterances
            .Where(turn => turn.MeetingId == meeting)
            .OrderBy(turn => turn.Ordinal)
            .AsEnumerable()
            .Select(turn => $"{turn.Ordinal}|{turn.SpeakerLabel}|{turn.Confidence}|{turn.Text}"),
    ];

    /// <summary>
    /// The meeting's filed response replaced by one carrying confidences the corpus will not store,
    /// leaving the row that names it alone.
    /// </summary>
    /// <remarks>
    /// The row is left alone on purpose: nothing on the render path checks a response against the
    /// size and the hash its row carries, so the swap is invisible to a render, which is what a
    /// folder half restored from somewhere else comes to.
    /// </remarks>
    private static void OffTheScale(CorpusDbContext context, DirectoryInfo root, Guid meeting)
    {
        var filed = context.Artifacts.Single(artifact =>
            artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.DeepgramResponse);
        var path = CorpusFiles.Locate(root, filed.RelativePath).FullName;

        File.WriteAllText(
            path, CorruptedResponses.WithConfidenceOffTheScale(File.ReadAllText(path)));
    }

    /// <summary>
    /// The one assignment a render makes without being asked: the microphone caught one voice, and
    /// somebody has said whose microphone it is.
    /// </summary>
    /// <remarks>
    /// The three on the loopback are the control. They come through the same render and stay as
    /// the labels the provider wrote, because which of them is who is exactly what the recording
    /// cannot know.
    /// </remarks>
    [Fact]
    public void The_microphones_own_voice_reads_as_whoever_said_they_are_using_this()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        var ada = new CorpusEditor(context, When).SetMe("Ada");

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

    /// <summary>
    /// The same meeting in a corpus nobody has answered in. There is nobody to settle a voice
    /// onto, so every speaker reads as its label — which is the state the question on the opening
    /// screen exists to end.
    /// </summary>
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

    /// <summary>
    /// The answer arriving after the meeting did. Every door that derives a meeting's turns comes
    /// through here — filing a response, rendering one at a prompt, rebuilding, and the sweep the
    /// application runs at launch — so which of them somebody happens to run next cannot decide
    /// whether their own voice reads as a name.
    /// </summary>
    /// <remarks>
    /// Three contexts, closed between: the corpus is what carries this from one to the next, and a
    /// single warm one would let the change tracker answer where two commands on two days will not.
    /// </remarks>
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
            new CorpusEditor(answering, When).SetMe("Ada");
        }

        using var rendering = corpus.OpenMigrated();
        var rendered = MeetingRenderer.Render(rendering, meeting, When);

        rendering.SpeakerAssignments.Single().SpeakerLabel.ShouldBe("ch1:speaker_0");
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("## Ada — ");
    }

    /// <summary>
    /// A render derives what the response says and never overrules what somebody said. The label
    /// the microphone would have settled is already somebody else's answer, so it stays theirs.
    /// </summary>
    [Fact]
    public void What_the_microphone_would_settle_never_overrules_what_a_person_resolved()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root);
        new CorpusEditor(context, When).SetMe("Ada");
        Resolved(context, meeting, "ch1:speaker_0", "Jo");

        var rendered = MeetingRenderer.Render(context, meeting, When);

        context.SpeakerAssignments.Single().AssignedBy.ShouldBe(SpeakerAssignmentSource.Person);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, rendered.Transcript.RelativePath).FullName)
            .ShouldContain("## Jo — ");
    }

    /// <summary>
    /// A label is a place in the audio, and a meeting re-derived into another set of them leaves
    /// rows saying somebody spoke where this corpus now reads nobody. The one somebody resolved on
    /// a label the new turns still carry is the control: it is the row that must not go.
    /// </summary>
    /// <remarks>
    /// Both labels come from <see cref="SpeakerLabels.For"/> and neither is spelled out, which is
    /// the criterion <c>ISA.md</c> records against the importer. The stranded one is a speaker
    /// number the fixture's loopback does not reach; that it is stranded is asserted off the turns
    /// the render actually wrote rather than assumed.
    /// </remarks>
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

    /// <summary>
    /// A render the corpus refuses costs a meeting nothing at all — including the rows somebody
    /// made by listening, which are the most expensive kind to lose for a render that did not
    /// happen. The delete lives inside the swap's savepoint so that stays true however the refusal
    /// arrives.
    /// </summary>
    /// <remarks>
    /// Driven through the same <c>ck_utterances_confidence</c> refusal
    /// <see cref="A_render_outside_a_transaction_leaves_a_refused_meeting_the_turns_it_had"/> uses,
    /// and for the same reason: it is the one refusal that arrives from inside the save with the
    /// swap already under way. Red the day the delete is taken outside the swap's transaction —
    /// which is what putting it in <c>Project</c>, beside <c>AssignMicrophone</c>, would do on
    /// the path where the render holds no transaction of its own.
    /// </remarks>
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

    /// <summary>Every assignment in the corpus as text, for comparing across a refused render.</summary>
    private static List<string> Voices(CorpusDbContext context) =>
    [
        .. context.SpeakerAssignments.AsNoTracking()
            .OrderBy(row => row.SpeakerLabel)
            .AsEnumerable()
            .Select(row => $"{row.MeetingId}|{row.SpeakerLabel}|{row.PersonId}|{row.AssignedBy}"),
    ];

    /// <summary>
    /// Somebody saying who a speaker label is: the row a render reads to put a name in the
    /// transcript, written here without the screen that will offer it.
    /// </summary>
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

    /// <summary>
    /// The audio row <c>MeetingIntake</c>'s doors ask for before filing a response onto a meeting.
    /// </summary>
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

    /// <summary>A meeting with its paid response in the corpus, ready to be rendered from.</summary>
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
