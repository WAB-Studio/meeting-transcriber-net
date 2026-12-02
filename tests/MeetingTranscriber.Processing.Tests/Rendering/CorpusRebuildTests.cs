using System.Text;
using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.ActionItems;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Processing.Rendering;
using MeetingTranscriber.Processing.Tests.Deepgram;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Processing.Tests.Rendering;

public class CorpusRebuildTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 3, 4, 14, 0, 0, TimeSpan.Zero));

    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public void A_rebuild_leaves_every_meeting_with_the_card_that_names_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetings = DeepgramFixtures.All.Select(fixture => Recorded(context, corpus.Root, fixture)).ToArray();
        context.Artifacts.Where(artifact => artifact.Kind == ArtifactKind.Manifest).ShouldBeEmpty();

        CorpusRebuild.Run(context, When);

        foreach (var meeting in meetings)
        {
            var manifest = context.Artifacts.Single(
                artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.Manifest);
            manifest.Origin.ShouldBe(ArtifactOrigin.Source);
            MeetingManifest.Read(CorpusFiles.Locate(corpus.Root, manifest.RelativePath))!
                .MeetingId.ShouldBe(meeting);
        }
    }

    [Fact]
    public void A_rebuild_brings_a_card_up_to_a_title_somebody_changed_since()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        CorpusRebuild.Run(context, When);

        context.Meetings.Single(row => row.Id == meeting).Title = "la que renombraron después";
        context.SaveChanges();

        CorpusRebuild.Run(context, When);

        var manifest = context.Artifacts.Single(
            artifact => artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.Manifest);
        MeetingManifest.Read(CorpusFiles.Locate(corpus.Root, manifest.RelativePath))!
            .Title.ShouldBe("la que renombraron después");
    }

    [Fact]
    public void Every_meeting_that_is_still_here_is_rebuilt()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meetings = DeepgramFixtures.All.Select(fixture => Recorded(context, corpus.Root, fixture)).ToArray();

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(meetings.Length);
        report.CouldNotRebuild.ShouldBeEmpty();
        report.Turns.ShouldBe(context.Utterances.Count());
        report.Turns.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Rebuilding_produces_the_same_projections_and_the_same_files()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        foreach (var fixture in DeepgramFixtures.All)
        {
            Recorded(context, corpus.Root, fixture);
        }

        CorpusRebuild.Run(context, When);
        var turns = Turns(context);
        var derived = Derived(context);

        CorpusRebuild.Run(context, When + Duration.FromMilliseconds(60_000));

        Turns(context).ShouldBe(turns);
        Derived(context).ShouldBe(derived);
    }

    [Fact]
    public void A_claim_still_points_at_the_turn_it_came_from()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        CorpusRebuild.Run(context, When);

        var cited = context.Utterances.OrderBy(turn => turn.Ordinal).Skip(3).First();
        var run = Extracted(context, meeting);
        Claim(context, meeting, run, cited);

        CorpusRebuild.Run(context, When);

        context.Utterances.ShouldAllBe(turn => turn.Id != cited.Id);
        var decision = context.Decisions.Single();
        context.Utterances
            .Single(turn => turn.MeetingId == decision.MeetingId
                && turn.Ordinal == decision.Evidence.UtteranceOrdinal)
            .Text.ShouldBe(cited.Text);
        var question = context.OpenQuestions.Single();
        context.Utterances
            .Single(turn => turn.MeetingId == question.MeetingId
                && turn.Ordinal == question.Evidence.UtteranceOrdinal)
            .Text.ShouldBe(cited.Text);
        context.ActionItemProgress.Single().State.ShouldBe(ActionItemState.Done);
    }

    [Fact]
    public void What_the_rebuild_cannot_produce_again_it_does_not_delete()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        CorpusRebuild.Run(context, When);
        var run = Extracted(context, meeting);
        Claim(context, meeting, run, context.Utterances.First());

        CorpusRebuild.Run(context, When);

        context.Decisions.Count().ShouldBe(1);
        context.ActionItems.Count().ShouldBe(1);
        context.OpenQuestions.Count().ShouldBe(1);
    }

    [Fact]
    public void The_human_layer_comes_through_untouched()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        CorpusRebuild.Run(context, When);

        var human = new TestCorpusEditor(context, TimeProvider.System);
        var techsed = human.Root(NodeKind.Organization, "TechSed");
        var somebody = human.SetMe("Renata");
        human.Join(somebody, techsed);
        human.Link(meeting, techsed, MeetingNodeRole.WorkOf);
        human.Name(meeting, somebody, MeetingPersonRole.Attended);
        human.Assign(meeting, context.Utterances.First().SpeakerLabel, somebody);
        human.Correct("quati", "Coati");

        var before = HumanEdits(context);

        CorpusRebuild.Run(context, When);

        HumanEdits(context).ShouldBe(before);
    }

    [Fact]
    public void A_meeting_whose_response_is_gone_is_named_and_the_rest_still_rebuild()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        var lost = Recorded(context, corpus.Root, DeepgramFixtures.SingleTrackDiarized);
        CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(lost, "deepgram.json")).Delete();

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(1);
        report.CouldNotRebuild.ShouldHaveSingleItem().ShouldContain(lost.ToString());
        context.Utterances.ShouldAllBe(turn => turn.MeetingId != lost);
    }

    [Fact]
    public void A_response_the_parser_cannot_read_costs_that_meeting_and_neither_side_of_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var older = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var unreadable = Filed(context, SourceProfile.Multichannel, Later(1), Truncated());
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(2));

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(2);
        Files(context, older).ShouldBe(Rebuilt, ignoreOrder: true);
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);

        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(unreadable.ToString());
        line.ShouldContain("stops early");
    }

    [Fact]
    public void A_response_that_disagrees_with_its_profile_costs_only_its_own_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var mismatched = Filed(
            context, SourceProfile.Multichannel, When, Copied(DeepgramFixtures.SingleTrackDiarized));
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, Later(1));

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(1);
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);

        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(mismatched.ToString());
        line.ShouldContain("needs 2 channel(s), got 1");
    }

    [Fact]
    public void A_refusal_no_list_would_have_carried_costs_only_its_own_meeting()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var impossible = Filed(context, SourceProfile.Multichannel, When, WithSpeakerBelowZero());
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, Later(1));

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(1);
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);

        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(impossible.ToString());
        line.ShouldContain("A provider numbers speakers from zero");
    }

    [Fact]
    public void A_meeting_refused_after_its_turns_were_written_leaves_the_corpus_saying_one_thing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var blocked = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(1));
        Directory.CreateDirectory(
            CorpusFiles.Locate(corpus.Root, CorpusFiles.PathFor(blocked, "transcript.md")).FullName);

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(1);
        report.CouldNotRebuild.ShouldHaveSingleItem().ShouldContain(blocked.ToString());
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);

        Files(context, blocked).ShouldBe([ArtifactKind.Manifest]);
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_the_corpus_refuses_as_it_saves_leaves_the_next_one_a_clean_change_tracker()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var older = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var refused = Filed(context, SourceProfile.Multichannel, Later(1), WithConfidenceOffTheScale());
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(2));

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(2);
        Files(context, older).ShouldBe(Rebuilt, ignoreOrder: true);
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);

        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(refused.ToString());
        line.ShouldContain("ck_utterances_confidence");

        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_refused_as_it_saves_keeps_the_turns_it_already_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var losing = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(1));
        CorpusRebuild.Run(context, When);

        var had = Turns(context, losing);
        had.ShouldNotBeEmpty();
        Refiled(context, corpus.Root, losing, WithConfidenceOffTheScale());

        var report = CorpusRebuild.Run(context, Later(2));

        report.Meetings.ShouldBe(1);
        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(losing.ToString());
        line.ShouldContain("ck_utterances_confidence");

        Turns(context, losing).ShouldBe(had);

        Files(context, losing).ShouldBe(Rebuilt, ignoreOrder: true);
        Files(context, newer).ShouldBe(Rebuilt, ignoreOrder: true);
    }

    [Fact]
    public void A_meeting_whose_second_derived_file_cannot_be_written_keeps_both_of_the_ones_it_had()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var blocked = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var newer = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(1));
        CorpusRebuild.Run(context, When);

        var had = Rendered(context, corpus.Root, blocked);
        var hadTurns = Turns(context, blocked);
        Corrected(context, "niebla", "neblina");

        RebuildReport report;
        using (Holding(context, blocked, "utterances.jsonl"))
        {
            report = CorpusRebuild.Run(context, Later(2));
        }

        report.Meetings.ShouldBe(1);
        report.CouldNotRebuild.ShouldHaveSingleItem().ShouldContain(blocked.ToString());

        Rendered(context, corpus.Root, blocked).ShouldBe(had);
        Turns(context, blocked).ShouldBe(hadTurns);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();

        Rendered(context, corpus.Root, newer).ShouldAllBe(file => file.Contains("neblina", StringComparison.Ordinal));
        had.ShouldAllBe(file => !file.Contains("neblina", StringComparison.Ordinal));
    }

    [Fact]
    public void A_meeting_refused_with_cited_turns_costs_that_meeting_and_not_the_run()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var losing = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var behind = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(1));
        CorpusRebuild.Run(context, When);

        var quoted = Claimed(context, losing);
        var quotedBehind = Claimed(context, behind);
        var had = Turns(context, losing);
        Refiled(context, corpus.Root, losing, WithConfidenceOffTheScale());

        var report = CorpusRebuild.Run(context, Later(2));

        report.Meetings.ShouldBe(1);
        report.CouldNotRebuild.ShouldHaveSingleItem().ShouldContain(losing.ToString());
        Turns(context, losing).ShouldBe(had);

        Resolved(context, losing).ShouldBe(quoted);
        Resolved(context, behind).ShouldBe(quotedBehind);
    }

    [Fact]
    public void A_response_that_no_longer_reaches_a_cited_turn_costs_that_meeting_and_not_the_run()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var losing = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, When);
        var behind = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelOneVoiceMe, Later(1));
        CorpusRebuild.Run(context, When);

        var quoted = ClaimedOnItsLastTurn(context, losing);
        var quotedBehind = Claimed(context, behind);
        var had = Turns(context, losing);
        Refiled(context, corpus.Root, losing, Copied(DeepgramFixtures.TwoChannelOneVoiceMe));

        had.Count.ShouldBeGreaterThan(Turns(context, behind).Count);

        var report = CorpusRebuild.Run(context, Later(2));

        report.Meetings.ShouldBe(1);
        var line = report.CouldNotRebuild.ShouldHaveSingleItem();
        line.ShouldContain(losing.ToString());
        line.ShouldContain("citing nothing");

        Turns(context, losing).ShouldBe(had);
        Files(context, losing).ShouldBe(Rebuilt, ignoreOrder: true);
        Resolved(context, losing).ShouldBe(quoted);
        Resolved(context, behind).ShouldBe(quotedBehind);
    }

    [Fact]
    public void A_meeting_refused_first_leaves_the_claims_of_the_meetings_behind_it_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var cited = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort, Later(1));
        CorpusRebuild.Run(context, When);
        var turn = context.Utterances.OrderBy(row => row.Ordinal).Skip(3).First();
        Claim(context, cited, Extracted(context, cited), turn);

        Filed(context, SourceProfile.Multichannel, When, Truncated());

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(1);
        report.CouldNotRebuild.ShouldHaveSingleItem().ShouldContain("stops early");
        context.Utterances.ShouldAllBe(row => row.Id != turn.Id);
        var decision = context.Decisions.Single();
        context.Utterances
            .Single(row => row.MeetingId == decision.MeetingId
                && row.Ordinal == decision.Evidence.UtteranceOrdinal)
            .Text.ShouldBe(turn.Text);
    }

    [Fact]
    public void A_meeting_the_rebuild_could_not_render_keeps_its_card_and_neither_derived_file()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var unreadable = Filed(context, SourceProfile.Multichannel, When, Truncated());

        CorpusRebuild.Run(context, When).CouldNotRebuild.ShouldHaveSingleItem();

        Files(context, unreadable).ShouldBe([ArtifactKind.Manifest]);
        MeetingManifest.Read(CorpusFiles.Locate(
                corpus.Root,
                context.Artifacts.Single(artifact => artifact.MeetingId == unreadable
                    && artifact.Kind == ArtifactKind.Manifest).RelativePath))!
            .MeetingId.ShouldBe(unreadable);
        context.Utterances.ShouldAllBe(turn => turn.MeetingId != unreadable);
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void A_meeting_being_deleted_is_not_rebuilt()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        var leaving = $"UPDATE meetings SET lifecycle_state = 'deleting', deleted_at = '{When}';";
        context.Database.ExecuteSqlRaw(leaving);

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(0);
        context.Utterances.ShouldBeEmpty();
        _ = meeting;
    }

    [Fact]
    public void Search_answers_over_the_rebuilt_turns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Recorded(context, corpus.Root, DeepgramFixtures.TwoChannelShort);
        CorpusRebuild.Run(context, When);

        var word = new string([.. context.Utterances.First().Text.Split(' ')[0].Where(char.IsLetterOrDigit)]);
        var before = CorpusSearch.Find(context, word, limit: 100).Count;
        before.ShouldBeGreaterThan(0);

        CorpusRebuild.Run(context, When);

        CorpusSearch.Find(context, word, limit: 100).Count.ShouldBe(before);
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void A_corpus_of_every_fixture_several_times_over_rebuilds_in_one_pass()
    {
        const int Rounds = 6;

        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        for (var round = 0; round < Rounds; round++)
        {
            foreach (var fixture in DeepgramFixtures.All)
            {
                Recorded(context, corpus.Root, fixture);
            }
        }

        var report = CorpusRebuild.Run(context, When);

        report.Meetings.ShouldBe(Rounds * DeepgramFixtures.All.Count());
        report.CouldNotRebuild.ShouldBeEmpty();
        report.Turns.ShouldBe(context.Utterances.Count());
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
    }

    private static List<string> Turns(CorpusDbContext context, Guid? meeting = null) =>
    [
        .. context.Utterances
            .Where(turn => meeting == null || turn.MeetingId == meeting)
            .OrderBy(turn => turn.MeetingId)
            .ThenBy(turn => turn.Ordinal)
            .AsEnumerable()
            .Select(turn =>
                $"{turn.MeetingId}|{turn.Ordinal}|{turn.Start.Milliseconds}|{turn.End.Milliseconds}"
                + $"|{turn.Channel}|{turn.SpeakerLabel}|{turn.Confidence}|{turn.Text}"),
    ];

    private static List<string> Derived(CorpusDbContext context) =>
    [
        .. context.Artifacts
            .Where(artifact => artifact.Origin == ArtifactOrigin.Derived)
            .OrderBy(artifact => artifact.RelativePath)
            .AsEnumerable()
            .Select(artifact => $"{artifact.RelativePath}|{artifact.ByteSize}|{artifact.Sha256}"),
    ];

    private static List<string> HumanEdits(CorpusDbContext context) =>
    [
        .. context.Nodes.AsEnumerable().Select(node => $"node|{node.Id}|{node.Name}|{node.Kind}"),
        .. context.People.AsEnumerable().Select(person => $"person|{person.Id}|{person.DisplayName}|{person.IsMe}"),
        .. context.Affiliations.AsEnumerable().Select(spell => $"at|{spell.PersonId}|{spell.OrganizationId}"),
        .. context.MeetingNodes.AsEnumerable().Select(link => $"link|{link.MeetingId}|{link.NodeId}|{link.Role}"),
        .. context.MeetingPeople.AsEnumerable().Select(named => $"named|{named.MeetingId}|{named.PersonId}|{named.Role}"),
        .. context.SpeakerAssignments.AsEnumerable()
            .Select(assignment => $"speaker|{assignment.MeetingId}|{assignment.SpeakerLabel}|{assignment.PersonId}"),
        .. context.TerminologyCorrections.AsEnumerable()
            .Select(correction => $"term|{correction.WrongText}|{correction.CorrectText}"),
    ];

    private static readonly ArtifactKind[] Rebuilt =
        [ArtifactKind.Manifest, ArtifactKind.Transcript, ArtifactKind.Utterances];

    private static UtcTimestamp Later(int hours) => When + Duration.FromMilliseconds(hours * 3_600_000L);

    private static ArtifactKind[] Files(CorpusDbContext context, Guid meeting) => context.Artifacts
        .Where(artifact => artifact.MeetingId == meeting && artifact.Kind != ArtifactKind.DeepgramResponse)
        .Select(artifact => artifact.Kind)
        .ToArray();

    private static Guid Recorded(
        CorpusDbContext context, DirectoryInfo root, string fixture, UtcTimestamp? startedAt = null) =>
        Filed(context, DeepgramFixtures.ProfileOf(fixture), startedAt ?? When, Copied(fixture));

    private static Guid Filed(
        CorpusDbContext context,
        SourceProfile profile,
        UtcTimestamp startedAt,
        Action<Stream> response)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            StartedAt = startedAt,
            SourceProfile = profile,
            Language = "es",
            CreatedAt = When,
            UpdatedAt = When,
        };
        context.Meetings.Add(meeting);
        context.SaveChanges();

        DurableArtifact.Write(
            context,
            meeting.Id,
            ArtifactKind.DeepgramResponse,
            CorpusFiles.PathFor(meeting.Id, "deepgram.json"),
            When,
            response);

        return meeting.Id;
    }

    private static void Refiled(
        CorpusDbContext context, DirectoryInfo root, Guid meeting, Action<Stream> response)
    {
        var filed = context.Artifacts.Single(artifact =>
            artifact.MeetingId == meeting && artifact.Kind == ArtifactKind.DeepgramResponse);

        using var bytes = CorpusFiles.Locate(root, filed.RelativePath).Create();
        response(bytes);
    }

    private static List<string> Rendered(CorpusDbContext context, DirectoryInfo root, Guid meeting) =>
    [
        .. context.Artifacts
            .Where(artifact => artifact.MeetingId == meeting && artifact.Origin == ArtifactOrigin.Derived)
            .OrderBy(artifact => artifact.RelativePath)
            .AsEnumerable()
            .Select(artifact => File.ReadAllText(CorpusFiles.Locate(root, artifact.RelativePath).FullName)),
    ];

    private static FileStream Holding(CorpusDbContext context, Guid meeting, string name) =>
        new(
            CorpusFiles.Locate(context.Root, CorpusFiles.PathFor(meeting, name)).FullName,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);

    private static void Corrected(CorpusDbContext context, string wrong, string right)
    {
        context.TerminologyCorrections.Add(new TerminologyCorrection
        {
            Id = Guid.NewGuid(),
            WrongText = wrong,
            CorrectText = right,
            MatchMode = TerminologyMatchMode.Exact,
            CreatedAt = When,
        });
        context.SaveChanges();
    }

    private static Action<Stream> Copied(string fixture) => stream =>
    {
        using var response = File.OpenRead(DeepgramFixtures.PathOf(fixture));
        response.CopyTo(stream);
    };

    private static Action<Stream> Truncated(string fixture = DeepgramFixtures.TwoChannelShort) => stream =>
    {
        using var response = File.OpenRead(DeepgramFixtures.PathOf(fixture));
        var head = new byte[4096];
        response.ReadExactly(head);
        stream.Write(head);
    };

    private static Action<Stream> WithSpeakerBelowZero(string fixture = DeepgramFixtures.TwoChannelShort) =>
        stream =>
        {
            var response = File.ReadAllText(DeepgramFixtures.PathOf(fixture));
            response.ShouldContain(@"""speaker"":0");
            stream.Write(Encoding.UTF8.GetBytes(response.Replace(@"""speaker"":0", @"""speaker"":-1", StringComparison.Ordinal)));
        };

    private static Action<Stream> WithConfidenceOffTheScale(
        string fixture = DeepgramFixtures.TwoChannelShort) =>
        stream => stream.Write(Encoding.UTF8.GetBytes(CorruptedResponses.WithConfidenceOffTheScale(
            File.ReadAllText(DeepgramFixtures.PathOf(fixture)))));

    private static string Claimed(CorpusDbContext context, Guid meeting) => Claiming(
        context,
        context.Utterances
            .Where(row => row.MeetingId == meeting)
            .OrderBy(row => row.Ordinal)
            .Skip(3)
            .First());

    private static string ClaimedOnItsLastTurn(CorpusDbContext context, Guid meeting) => Claiming(
        context,
        context.Utterances
            .Where(row => row.MeetingId == meeting)
            .OrderByDescending(row => row.Ordinal)
            .First());

    private static string Claiming(CorpusDbContext context, Utterance cited)
    {
        Claim(context, cited.MeetingId, Extracted(context, cited.MeetingId), cited);
        return cited.Text;
    }

    private static string Resolved(CorpusDbContext context, Guid meeting)
    {
        var decision = context.Decisions.Single(row => row.MeetingId == meeting);

        return context.Utterances
            .Single(row => row.MeetingId == meeting && row.Ordinal == decision.Evidence.UtteranceOrdinal)
            .Text;
    }

    private static Guid Extracted(CorpusDbContext context, Guid meeting)
    {
        var job = Guid.NewGuid().ToString().ToUpperInvariant();
        var run = Guid.NewGuid();
        var owner = meeting.ToString().ToUpperInvariant();

        var accepted = $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{job}', '{owner}', 'extract', 'succeeded', 'extract/{owner}', '{When}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{run.ToString().ToUpperInvariant()}', '{owner}', '{job}', 'claude_code', '1', '1',
                    '{Sha256}', '{When}', '{When}');
            """;
        context.Database.ExecuteSqlRaw(accepted);

        return run;
    }

    private static void Claim(CorpusDbContext context, Guid meeting, Guid run, Utterance cited)
    {
        var evidence = new Citation
        {
            MeetingId = meeting,
            UtteranceOrdinal = cited.Ordinal,
            Start = cited.Start,
            End = cited.End,
            SpeakerLabel = cited.SpeakerLabel,
            QuotedText = cited.Text,
            SourceArtifactSha256 = Sha256,
        };

        context.Decisions.Add(new Decision
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run,
            Ordinal = 0,
            Statement = "lo decidido",
            Evidence = evidence,
            CreatedAt = When,
        });
        context.ActionItems.Add(new ActionItem
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run,
            Ordinal = 0,
            Statement = "lo pendiente",
            Evidence = evidence,
            CreatedAt = When,
        });
        context.OpenQuestions.Add(new OpenQuestion
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting,
            ExtractionRunId = run,
            Ordinal = 0,
            Question = "lo que quedó abierto",
            Evidence = evidence,
            CreatedAt = When,
        });
        context.ActionItemProgress.Add(new ActionItemProgress
        {
            ExtractionRunId = run,
            Ordinal = 0,
            State = ActionItemState.Done,
            UpdatedAt = When,
        });
        context.SaveChanges();
    }
}
