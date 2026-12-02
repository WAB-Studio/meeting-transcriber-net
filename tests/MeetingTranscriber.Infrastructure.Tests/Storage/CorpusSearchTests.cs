using System.Data;

using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.People;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Meetings;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusSearchTests
{
    [Fact]
    public void A_hit_carries_the_meeting_the_date_the_title_a_snippet_and_where_it_was_said()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "presupuesto", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.MeetingId.ShouldBe(written.Budget);
        hit.StartedAt.ShouldBe(Corpus.March);
        hit.Title.ShouldBe(Corpus.BudgetTitle);
        hit.Source.ShouldBe(SearchSource.Turn);
        hit.Snippet.ShouldContain("presupuesto");
        hit.Ordinal.ShouldBe(1);
        hit.Start.ShouldBe(Duration.FromMilliseconds(1000));
        hit.End.ShouldBe(Duration.FromMilliseconds(2000));
    }

    [Fact]
    public void A_summary_answers_too_and_says_it_has_no_place_on_the_timeline()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "cierre", CorpusSearch.DefaultLimit)
            .ShouldHaveSingleItem();

        hit.Source.ShouldBe(SearchSource.Summary);
        hit.Snippet.ShouldContain("cierre");
        hit.Ordinal.ShouldBeNull();
        hit.Start.ShouldBeNull();
        hit.End.ShouldBeNull();
    }

    [Fact]
    public void One_search_asks_more_than_one_index()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var sources = CorpusSearch.Find(context, "coati", CorpusSearch.DefaultLimit).Select(hit => hit.Source).Distinct().Order();

        sources.ShouldBe([SearchSource.Turn, SearchSource.Summary]);
    }

    [Fact]
    public void The_snippet_is_an_excerpt_and_not_the_whole_turn()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "aguja", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.Snippet.ShouldContain("aguja");
        hit.Snippet.ShouldContain("…");
        hit.Snippet.Length.ShouldBeLessThan(Corpus.Haystack.Length);
    }

    [Fact]
    public void A_search_returns_at_most_what_it_was_asked_for()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        CorpusSearch.Find(context, "comun", CorpusSearch.DefaultLimit).Count.ShouldBe(CorpusSearch.DefaultLimit);
        CorpusSearch.Find(context, "comun", limit: 3).Count.ShouldBe(3);
    }

    [Fact]
    public void The_best_match_comes_first()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var first = CorpusSearch.Find(context, "aguja", CorpusSearch.DefaultLimit).First();

        first.Snippet.ShouldContain("aguja");

        var ranked = CorpusSearch.Find(context, "ranking", CorpusSearch.DefaultLimit).Select(hit => hit.Ordinal).ToArray();
        ranked.ShouldBe([Corpus.DenseOrdinal, Corpus.SparseOrdinal]);
    }

    [Theory]
    [InlineData("presupuesto AND cliente", 1)]
    [InlineData("presupuesto AND inexistente", 0)]
    [InlineData("\"el presupuesto del cliente\"", 1)]
    [InlineData("\"del presupuesto el\"", 0)]
    [InlineData("presu*", 1)]
    public void The_query_is_the_index_query_language(string query, int expected)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        CorpusSearch.Find(context, query, CorpusSearch.DefaultLimit).Count.ShouldBe(expected);
    }

    [Fact]
    public void A_query_the_index_cannot_parse_says_so_and_names_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var refused = Should.Throw<CorpusSearchException>(() => CorpusSearch.Find(context, "presupuesto AND", CorpusSearch.DefaultLimit));

        refused.Message.ShouldContain("presupuesto AND");
        refused.InnerException.ShouldBeOfType<SqliteException>().SqliteErrorCode.ShouldBe(1);
    }

    [Fact]
    public void A_corpus_that_will_not_answer_is_not_reported_as_a_bad_search()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        CorpusSearch.Find(context, "presupuesto", CorpusSearch.DefaultLimit).ShouldNotBeEmpty();

        Sql.Execute(context, "DROP TABLE utterances_fts;");

        var broken = Should.Throw<SqliteException>(() => CorpusSearch.Find(context, "presupuesto", CorpusSearch.DefaultLimit));

        broken.SqliteErrorCode.ShouldBe(1);
        broken.Message.ShouldContain("utterances_fts");
    }

    [Fact]
    public void A_search_leaves_the_connection_as_it_found_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        context.Database.GetDbConnection().State.ShouldBe(ConnectionState.Closed);

        CorpusSearch.Find(context, "presupuesto", CorpusSearch.DefaultLimit).ShouldNotBeEmpty();

        context.Database.GetDbConnection().State.ShouldBe(ConnectionState.Closed);
    }

    [Fact]
    public void A_term_also_finds_a_meeting_where_it_came_out_the_way_a_correction_says_it_gets_written_wrong()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        Alone(context, "cuokka al fondo");

        Sql.Execute(context, $"""
            INSERT INTO nodes (id, kind, name, depth, parent_id, parent_kind, parent_depth, created_at, updated_at)
            VALUES ('55555555-5555-5555-5555-555555555555', 'organization', 'Otra', 0, NULL, NULL, NULL,
                    '{Corpus.When}', '{Corpus.When}');
            """);
        var somewhereElse = context.Nodes.Single(node => node.Name == "Otra");
        new TestCorpusEditor(context, TimeProvider.System).Correct("cuokka", "Quokka", under: somewhereElse);

        var found = CorpusSearch.Find(context, "Quokka", CorpusSearch.DefaultLimit);

        found.ShouldContain(hit => hit.MeetingId == Guid.Parse(AloneId) && hit.Source == SearchSource.Turn);
    }

    [Fact]
    public void A_query_that_is_more_than_a_corrected_term_is_run_as_typed()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        Alone(context, "cuokka al fondo");
        new TestCorpusEditor(context, TimeProvider.System).Correct("cuokka", "Quokka");

        CorpusSearch.Find(context, "Quokka", CorpusSearch.DefaultLimit).ShouldNotBeEmpty();
        CorpusSearch.Find(context, "Quokka AND cuokka", CorpusSearch.DefaultLimit).ShouldBeEmpty();
        CorpusSearch.Find(context, "\"Quokka\" \"cuokka\"", CorpusSearch.DefaultLimit).ShouldBeEmpty();
    }

    [Fact]
    public void An_alias_holding_a_quote_still_searches()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        Alone(context, "cuok ka al fondo");
        new TestCorpusEditor(context, TimeProvider.System).Correct("cuok\"ka", "Quokka");

        CorpusSearch.Find(context, "Quokka", CorpusSearch.DefaultLimit).ShouldContain(hit => hit.MeetingId == Guid.Parse(AloneId));
        CorpusSearch.Find(context, "\"quokka\"", CorpusSearch.DefaultLimit).ShouldContain(hit => hit.MeetingId == Guid.Parse(AloneId));
    }

    private const string AloneId = "33333333-3333-3333-3333-333333333333";

    private static void Alone(CorpusDbContext context, string text)
    {
        Sql.Execute(context, $"""
            INSERT INTO meetings (id, title, context, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
            VALUES ('{AloneId}', 'sin clasificar', NULL, '{Corpus.When}', 'multichannel', 'es', 'active', '{Corpus.When}', '{Corpus.When}');
            INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
            VALUES ('{AloneId}-0', '{AloneId}', 0, 0, 1000, 0, 'ch0:speaker_0', '{text}');
            """);
    }

    [Fact]
    public void A_meeting_being_deleted_is_not_something_search_offers()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        CorpusSearch.Find(context, "presupuesto", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        Sql.Execute(context, $"""
            UPDATE meetings SET lifecycle_state = 'deleting', deleted_at = '{Corpus.When}'
            WHERE id = '{written.Budget}';
            """);

        foreach (var word in new[] { "presupuesto", "trimestral", "margen", "ticket", "Renata" })
        {
            CorpusSearch.Find(context, word, CorpusSearch.DefaultLimit).ShouldBeEmpty(word);
        }

        Sql.Execute(context, $"""
            UPDATE meetings SET lifecycle_state = 'deleting', deleted_at = '{Corpus.When}'
            WHERE id = '{written.Daily}';
            """);

        foreach (var word in new[]
            {
                "coati", "cierre", "pizarron", "formulario", "cronograma", "Tobias", "Ines", "Bruno",
            })
        {
            CorpusSearch.Find(context, word, CorpusSearch.DefaultLimit).ShouldBeEmpty(word);
        }
    }

    [Fact]
    public void A_meetings_own_words_are_something_search_finds()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        foreach (var word in new[] { "trimestral", "margen" })
        {
            var hit = CorpusSearch.Find(context, word, CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

            hit.Source.ShouldBe(SearchSource.Meeting);
            hit.MeetingId.ShouldBe(written.Budget);
            hit.Snippet.ShouldContain(word);
            hit.Ordinal.ShouldBeNull();
            hit.Start.ShouldBeNull();
            hit.End.ShouldBeNull();
        }
    }

    [Fact]
    public void A_meeting_is_found_by_the_thing_it_is_filed_under()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "ticket", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.Source.ShouldBe(SearchSource.Node);
        hit.MeetingId.ShouldBe(written.Budget);
        hit.Ordinal.ShouldBeNull();
    }

    [Fact]
    public void The_node_branch_reaches_the_whole_tree_and_says_so_when_the_tree_grows()
    {
        Node.MaxDepth.ShouldBe(
            2,
            "The node branch of CorpusSearch.Sql walks a node, its children and its grandchildren. "
            + "The tree just got deeper, so that walk needs another OR or search stops finding "
            + "meetings filed at the bottom of it.");
    }

    [Fact]
    public void A_meeting_is_found_by_the_organization_above_what_it_is_filed_under()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var found = CorpusSearch.Find(context, "Orchard", CorpusSearch.DefaultLimit);

        found.Select(hit => hit.Source).Distinct().ShouldHaveSingleItem().ShouldBe(SearchSource.Node);

        found.Select(hit => hit.MeetingId).Order().ShouldBe(
            new[] { written.Budget, written.Daily }.Order());
    }

    [Fact]
    public void A_meeting_is_found_by_somebody_it_names()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var attended = CorpusSearch.Find(context, "Renata", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();
        attended.Source.ShouldBe(SearchSource.Person);
        attended.MeetingId.ShouldBe(written.Budget);

        var subject = CorpusSearch.Find(context, "Tobias", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();
        subject.Source.ShouldBe(SearchSource.Person);
        subject.MeetingId.ShouldBe(written.Daily);
    }

    [Fact]
    public void A_meeting_is_found_by_the_name_somebody_gave_a_voice()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "Ines", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.Source.ShouldBe(SearchSource.Voice);
        hit.MeetingId.ShouldBe(written.Daily);
        hit.Snippet.ShouldContain("Ines");

        hit.Ordinal.ShouldBeNull();
        hit.Start.ShouldBeNull();
        hit.End.ShouldBeNull();
    }

    [Fact]
    public void A_voice_the_recording_settled_is_found_the_same_way_as_one_a_person_did()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        var hit = CorpusSearch.Find(context, "Bruno", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.Source.ShouldBe(SearchSource.Voice);
        hit.MeetingId.ShouldBe(written.Daily);
    }

    [Fact]
    public void Somebody_heard_on_two_voices_of_one_meeting_is_one_hit()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        Corpus.AlsoHeardOnASecondVoiceOfTheDaily(context);

        CorpusSearch.Find(context, "Ines", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_voice_whose_label_names_no_turn_is_not_somebody_the_corpus_knows_spoke()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);
        Corpus.HeardOnALabelThatNamesNoTurn(context);

        var hit = CorpusSearch.Find(context, "Renata", CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

        hit.Source.ShouldBe(SearchSource.Person);
        hit.MeetingId.ShouldBe(written.Budget);
    }

    [Fact]
    public void Somebody_a_meeting_names_and_also_heard_in_it_answers_as_both()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);
        Corpus.AlsoHeardOnAVoiceOfTheDaily(context);

        var found = CorpusSearch.Find(context, "Tobias", CorpusSearch.DefaultLimit);

        found.Select(hit => hit.MeetingId).Distinct().ShouldHaveSingleItem().ShouldBe(written.Daily);
        found.Select(hit => hit.Source).Order()
            .ShouldBe([SearchSource.Person, SearchSource.Voice]);
    }

    [Fact]
    public void Every_source_a_hit_can_carry_is_a_source_the_corpus_can_answer_with()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var answered = Corpus.Terms
            .SelectMany(term => CorpusSearch.Find(context, term, limit: 100))
            .Select(hit => hit.Source)
            .Distinct()
            .Order();

        answered.ShouldBe(Enum.GetValues<SearchSource>().Order());
    }

    [Fact]
    public void A_decision_an_action_and_an_open_question_are_each_found_where_they_were_said()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);

        foreach (var (word, source) in new[]
            {
                ("pizarron", SearchSource.Decision),
                ("formulario", SearchSource.Action),
                ("cronograma", SearchSource.Question),
            })
        {
            var hit = CorpusSearch.Find(context, word, CorpusSearch.DefaultLimit).ShouldHaveSingleItem();

            hit.Source.ShouldBe(source);
            hit.MeetingId.ShouldBe(written.Daily);
            hit.Ordinal.ShouldBe(Corpus.AnchorOrdinal);
            hit.Start.ShouldBe(Duration.FromMilliseconds(Corpus.AnchorOrdinal * 1000));
            hit.End.ShouldBe(Duration.FromMilliseconds((Corpus.AnchorOrdinal + 1) * 1000));
        }
    }

    [Fact]
    public void Only_the_extraction_a_person_accepted_last_answers()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        CorpusSearch.Find(context, "pizarron", CorpusSearch.DefaultLimit).ShouldHaveSingleItem()
            .Snippet.ShouldContain("decidido");
        CorpusSearch.Find(context, "formulario", CorpusSearch.DefaultLimit).ShouldHaveSingleItem()
            .Snippet.ShouldContain("pendiente");
        CorpusSearch.Find(context, "cronograma", CorpusSearch.DefaultLimit).ShouldHaveSingleItem()
            .Snippet.ShouldContain("resolver");
        CorpusSearch.Find(context, "cierre", CorpusSearch.DefaultLimit).ShouldHaveSingleItem()
            .Snippet.ShouldContain("sprint de coati");

        CorpusSearch.Find(context, "aceptar", CorpusSearch.DefaultLimit).ShouldBeEmpty();
    }

    [Fact]
    public void Search_and_the_meeting_screen_break_a_tie_between_two_accepted_runs_the_same_way()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Tied.Write(context);

        var hits = CorpusSearch.Find(context, "empatado", CorpusSearch.DefaultLimit);
        hits.Count.ShouldBe(2);

        var byCreation = hits.Single(hit => hit.MeetingId == Tied.BrokenByCreation);
        var byId = hits.Single(hit => hit.MeetingId == Tied.BrokenById);

        byCreation.Snippet.ShouldContain(Tied.CreatedLast);
        byId.Snippet.ShouldContain(Tied.HighestId);

        var reading = new MeetingRepository(context, TimeProvider.System);

        Decided(reading, Tied.BrokenByCreation).ShouldContain(Tied.CreatedLast);
        Decided(reading, Tied.BrokenById).ShouldContain(Tied.HighestId);
    }

    [Fact]
    public void Search_answers_out_of_the_summary_somebody_put_back()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var recorded = UtcTimestamp.From(new DateTimeOffset(2026, 8, 19, 9, 0, 0, TimeSpan.Zero));
        var meeting = MeetingRows.Recorded(context, recorded, ["turn 0"], root: corpus.Root);

        var older = UtcTimestamp.From(recorded.Value.AddHours(1));
        var newer = UtcTimestamp.From(recorded.Value.AddHours(2));
        var first = MeetingRows.Extracted(context, meeting, older, accepted: older, "primerazo");
        MeetingRows.Extracted(context, meeting, newer, accepted: newer, "segundazo");

        CorpusSearch.Find(context, "segundazo", CorpusSearch.DefaultLimit).ShouldNotBeEmpty();
        CorpusSearch.Find(context, "primerazo", CorpusSearch.DefaultLimit).ShouldBeEmpty();

        new MeetingRepository(context, TimeProvider.System).ShowSummary(meeting, first);

        CorpusSearch.Find(context, "primerazo", CorpusSearch.DefaultLimit).ShouldNotBeEmpty();
        CorpusSearch.Find(context, "segundazo", CorpusSearch.DefaultLimit).ShouldBeEmpty();
    }

    private static string Decided(MeetingRepository reading, Guid meetingId) =>
        reading.Of(meetingId).Insights.Things
            .Single(thing => thing.Kind == InsightKind.Decision)
            .Says;

    [Fact]
    public void A_meeting_filed_under_two_things_under_one_organization_comes_back_once_for_it()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var written = Corpus.Write(context);
        Corpus.AlsoUnderTheInitiative(context);

        CorpusSearch.Find(context, "Orchard", CorpusSearch.DefaultLimit)
            .Count(hit => hit.MeetingId == written.Budget)
            .ShouldBe(1);
    }

    [Fact]
    public void No_source_takes_the_whole_page_from_the_others()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);
        Corpus.ManyMoreMeetingsUnderSoporte(context, howMany: 40);

        var found = CorpusSearch.Find(context, "soporte", CorpusSearch.DefaultLimit);

        found.Count.ShouldBe(CorpusSearch.DefaultLimit);
        found.Count(hit => hit.Source == SearchSource.Node).ShouldBeGreaterThan(1);
        found.Count(hit => hit.Source == SearchSource.Turn).ShouldBeGreaterThan(1);
    }

    [Fact]
    public void Throwing_every_index_away_and_rebuilding_them_answers_exactly_the_same()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Corpus.Write(context);

        var before = Corpus.Everything(context);
        before.ShouldNotBeEmpty();

        foreach (var term in Corpus.Terms)
        {
            before.ShouldContain(line => line.StartsWith($"{term}: ", StringComparison.Ordinal), term);
        }

        CorpusIntegrity.RebuildSearchIndexes(context);

        Corpus.Everything(context).ShouldBe(before);
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }
}

internal sealed class Corpus
{
    public const string When = "2026-03-04T14:00:00.000Z";

    public const string Earlier = "2026-03-04T13:00:00.000Z";

    public const string BudgetTitle = "revision trimestral";

    public const string BudgetContext = "notas previas sobre el margen";

    public const string DailyTitle = "la diaria del equipo";

    public const string Haystack =
        "esto es un turno largo con mucho relleno alrededor de la palabra aguja para que el "
        + "recorte tenga algo que elidir a los dos lados y se note que no es el turno entero";

    public const int DenseOrdinal = 3;

    public const int SparseOrdinal = 4;

    public const int AnchorOrdinal = 5;

    private const int LoopbackOrdinal = 5 + CorpusSearch.DefaultLimit + 5;

    private const int MicrophoneOrdinal = LoopbackOrdinal + 1;

    private const int SplitLoopbackOrdinal = MicrophoneOrdinal + 1;

    private const int TobiasOrdinal = SplitLoopbackOrdinal + 1;

    public static readonly UtcTimestamp March = UtcTimestamp.Parse(When);

    public static readonly string[] Terms =
    [
        "presupuesto", "coati", "aguja", "ranking", "cierre", "comun", "turno7",
        "trimestral", "margen", "orchard", "soporte", "ticket", "renata", "tobias",
        "pizarron", "formulario", "cronograma", "ines", "bruno",
    ];

    private const string BudgetId = "11111111-1111-1111-1111-111111111111";
    private const string DailyId = "22222222-2222-2222-2222-222222222222";
    private const string JobId = "33333333-3333-3333-3333-333333333333";
    private const string RunId = "44444444-4444-4444-4444-444444444444";
    private const string OldJobId = "66666666-6666-6666-6666-666666666666";
    private const string OldRunId = "77777777-7777-7777-7777-777777777777";
    private const string UnacceptedJobId = "88888888-8888-8888-8888-888888888888";
    private const string UnacceptedRunId = "99999999-9999-9999-9999-999999999999";
    private const string OrchardId = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string SoporteId = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
    private const string TicketId = "cccccccc-cccc-cccc-cccc-cccccccccccc";
    private const string RenataId = "dddddddd-dddd-dddd-dddd-dddddddddddd";
    private const string TobiasId = "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee";
    private const string InesId = "ffffffff-ffff-ffff-ffff-ffffffffffff";
    private const string BrunoId = "ffffffff-ffff-ffff-ffff-fffffffffffe";
    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private Corpus()
    {
    }

    public Guid Budget => Guid.Parse(BudgetId);

    public Guid Daily => Guid.Parse(DailyId);

    public static Corpus Write(CorpusDbContext context)
    {
        Meeting(context, BudgetId, BudgetTitle, BudgetContext);
        Meeting(context, DailyId, DailyTitle, note: null);

        Turn(context, BudgetId, 0, "arrancamos la reunion");
        Turn(context, BudgetId, 1, "el presupuesto del cliente sube este trimestre");
        Turn(context, BudgetId, 2, Haystack);
        Turn(context, BudgetId, DenseOrdinal, "ranking ranking ranking");
        Turn(context, BudgetId, SparseOrdinal, "una sola mencion de ranking en medio de mucho texto "
            + "de relleno que no dice nada mas y sigue y sigue para bajar la densidad del termino");

        for (var ordinal = 5; ordinal < 5 + CorpusSearch.DefaultLimit + 5; ordinal++)
        {
            Turn(context, DailyId, ordinal, $"turno{ordinal} comun de coati");
        }

        Turn(context, DailyId, LoopbackOrdinal, "turno del otro lado del loopback", "ch0:speaker_1");
        Turn(context, DailyId, MicrophoneOrdinal, "turno dicho por el microfono", "ch1:speaker_0", channel: 1);

        Node(context, OrchardId, "organization", "Orchard", depth: 0);
        Node(context, SoporteId, "initiative", "Soporte", depth: 1, parent: OrchardId, parentKind: "organization");
        Node(context, TicketId, "topic", "ticket 4312", depth: 2, parent: SoporteId, parentKind: "initiative");
        Filed(context, BudgetId, TicketId, "work_of");
        Filed(context, DailyId, SoporteId, "work_of");

        Person(context, RenataId, "Renata");
        Person(context, TobiasId, "Tobias");
        Named(context, BudgetId, RenataId, "attended");
        Named(context, DailyId, TobiasId, "subject");

        Person(context, InesId, "Ines");
        Person(context, BrunoId, "Bruno", isMe: true);
        Voice(context, DailyId, "ch0:speaker_1", InesId, "person");
        Voice(context, DailyId, "ch1:speaker_0", BrunoId, "channel");

        Run(context, JobId, RunId, acceptedAt: When, createdAt: When);
        Run(context, OldJobId, OldRunId, acceptedAt: Earlier, createdAt: Earlier);
        Run(context, UnacceptedJobId, UnacceptedRunId, acceptedAt: null, createdAt: When);

        Summary(context, "55555555-5555-5555-5555-555555555555", RunId,
            "el cierre del sprint de coati", "coati queda listo para el cierre");
        Summary(context, "55555555-5555-5555-5555-555555555556", OldRunId,
            "el cierre del sprint anterior", "asi quedaba el cierre en la corrida vieja");
        Summary(context, "55555555-5555-5555-5555-555555555557", UnacceptedRunId,
            "el cierre sin aceptar", "nadie firmo este cierre");

        Left(context, "a", RunId, "lo del pizarron queda decidido", "queda pendiente el formulario",
            "sin resolver el cronograma");
        Left(context, "b", OldRunId, "el pizarron se decidia distinto", "otro formulario del run viejo",
            "el cronograma segun el run viejo");
        Left(context, "c", UnacceptedRunId, "el pizarron sin aceptar", "formulario sin aceptar",
            "cronograma sin aceptar");

        return new Corpus();
    }

    public static void AlsoUnderTheInitiative(CorpusDbContext context) =>
        Filed(context, BudgetId, SoporteId, "about");

    public static void AlsoHeardOnASecondVoiceOfTheDaily(CorpusDbContext context)
    {
        Turn(context, DailyId, SplitLoopbackOrdinal, "otro turno del loopback partido", "ch0:speaker_3");
        Voice(context, DailyId, "ch0:speaker_3", InesId, "person");
    }

    public static void AlsoHeardOnAVoiceOfTheDaily(CorpusDbContext context)
    {
        Turn(context, DailyId, TobiasOrdinal, "y otro turno mas del loopback", "ch0:speaker_2");
        Voice(context, DailyId, "ch0:speaker_2", TobiasId, "person");
    }

    public static void HeardOnALabelThatNamesNoTurn(CorpusDbContext context) =>
        Voice(context, BudgetId, "ch1:speaker_0", RenataId, "person");

    public static void ManyMoreMeetingsUnderSoporte(CorpusDbContext context, int howMany)
    {
        for (var n = 0; n < howMany; n++)
        {
            var id = $"7{n:0000000}-0000-0000-0000-000000000000";
            Meeting(context, id, $"reunion {n}", note: null);
            Filed(context, id, SoporteId, "work_of");
            Turn(context, id, 0, $"hablamos de soporte en la reunion {n}");
        }
    }

    public static List<string> Everything(CorpusDbContext context) =>
    [
        .. Terms.SelectMany(term => CorpusSearch.Find(context, term, limit: 100)
                .Select(hit => $"{term}: {hit.Source} {hit.MeetingId} {hit.Ordinal} {hit.Snippet}"))
            .Order(StringComparer.Ordinal),
    ];

    private static void Meeting(CorpusDbContext context, string id, string title, string? note) =>
        Sql.Execute(context, $"""
            INSERT INTO meetings (id, title, context, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
            VALUES ('{id}', '{title}', {(note is null ? "NULL" : $"'{note}'")}, '{When}', 'multichannel', 'es',
                    'active', '{When}', '{When}');
            """);

    private static void Turn(
        CorpusDbContext context,
        string meeting,
        int ordinal,
        string text,
        string label = "ch0:speaker_0",
        int channel = 0) =>
        Sql.Execute(context, $"""
            INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
            VALUES ('{meeting}-{ordinal}', '{meeting}', {ordinal}, {ordinal * 1000}, {(ordinal + 1) * 1000}, {channel},
                    '{label}', '{text}');
            """);

    private static void Node(
        CorpusDbContext context,
        string id,
        string kind,
        string name,
        int depth,
        string? parent = null,
        string? parentKind = null) =>
        Sql.Execute(context, $"""
            INSERT INTO nodes (id, kind, name, depth, parent_id, parent_kind, parent_depth, created_at, updated_at)
            VALUES ('{id}', '{kind}', '{name}', {depth},
                    {(parent is null ? "NULL" : $"'{parent}'")},
                    {(parentKind is null ? "NULL" : $"'{parentKind}'")},
                    {(parent is null ? "NULL" : $"{depth - 1}")},
                    '{When}', '{When}');
            """);

    private static void Filed(CorpusDbContext context, string meeting, string node, string role) =>
        Sql.Execute(context, $"""
            INSERT INTO meeting_nodes (meeting_id, node_id, role, created_at)
            VALUES ('{meeting}', '{node}', '{role}', '{When}');
            """);

    private static void Person(CorpusDbContext context, string id, string name, bool isMe = false) =>
        Sql.Execute(context, $"""
            INSERT INTO people (id, display_name, is_me, created_at, updated_at)
            VALUES ('{id}', '{name}', {(isMe ? 1 : 0)}, '{When}', '{When}');
            """);

    private static void Named(CorpusDbContext context, string meeting, string person, string role) =>
        Sql.Execute(context, $"""
            INSERT INTO meeting_people (meeting_id, person_id, role, created_at)
            VALUES ('{meeting}', '{person}', '{role}', '{When}');
            """);

    private static void Voice(
        CorpusDbContext context, string meeting, string label, string person, string assignedBy) =>
        Sql.Execute(context, $"""
            INSERT INTO speaker_assignments (meeting_id, speaker_label, person_id, assigned_by, assigned_at)
            VALUES ('{meeting}', '{label}', '{person}', '{assignedBy}', '{When}');
            """);

    private static void Run(
        CorpusDbContext context, string job, string run, string? acceptedAt, string createdAt) =>
        Sql.Execute(context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{job}', '{DailyId}', 'extract', 'succeeded', 'extract/{DailyId}/{job}', '{createdAt}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{run}', '{DailyId}', '{job}', 'claude_code', '1', '1', '{Sha256}',
                    {(acceptedAt is null ? "NULL" : $"'{acceptedAt}'")}, '{createdAt}');
            """);

    private static void Summary(
        CorpusDbContext context, string id, string run, string summary, string body) =>
        Sql.Execute(context, $"""
            INSERT INTO summaries (id, meeting_id, extraction_run_id, abstract, body, created_at)
            VALUES ('{id}', '{DailyId}', '{run}', '{summary}', '{body}', '{When}');
            """);

    private static void Left(
        CorpusDbContext context,
        string tag,
        string run,
        string decision,
        string action,
        string question) =>
        Sql.Execute(context, $"""
            INSERT INTO decisions (id, meeting_id, extraction_run_id, statement, ordinal,
                                   utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                   source_artifact_sha256, created_at)
            VALUES ('{tag}0000000-0000-0000-0000-000000000001', '{DailyId}', '{run}', '{decision}', 0,
                    {AnchorOrdinal}, {AnchorOrdinal * 1000}, {(AnchorOrdinal + 1) * 1000}, 'ch0:speaker_0',
                    'turno{AnchorOrdinal} comun de coati', '{Sha256}', '{When}');
            INSERT INTO action_items (id, meeting_id, extraction_run_id, statement, ordinal,
                                      utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                      source_artifact_sha256, created_at)
            VALUES ('{tag}0000000-0000-0000-0000-000000000002', '{DailyId}', '{run}', '{action}', 0,
                    {AnchorOrdinal}, {AnchorOrdinal * 1000}, {(AnchorOrdinal + 1) * 1000}, 'ch0:speaker_0',
                    'turno{AnchorOrdinal} comun de coati', '{Sha256}', '{When}');
            INSERT INTO open_questions (id, meeting_id, extraction_run_id, question, ordinal,
                                        utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                        source_artifact_sha256, created_at)
            VALUES ('{tag}0000000-0000-0000-0000-000000000003', '{DailyId}', '{run}', '{question}', 0,
                    {AnchorOrdinal}, {AnchorOrdinal * 1000}, {(AnchorOrdinal + 1) * 1000}, 'ch0:speaker_0',
                    'turno{AnchorOrdinal} comun de coati', '{Sha256}', '{When}');
            """);
}

internal static class Tied
{
    public const string Accepted = "2026-04-09T11:00:00.000Z";

    public const string Term = "empatado";

    public const string CreatedLast = "marcaposterior";

    public const string HighestId = "marcamayor";

    private const string Earlier = "2026-04-09T10:00:00.000Z";

    private const string CreationId = "31111111-1111-1111-1111-111111111111";

    private const string IdId = "32222222-2222-2222-2222-222222222222";

    private const string CreatedLastRun = "41000000-0000-0000-0000-000000000001";

    private const string CreatedFirstRun = "42000000-0000-0000-0000-000000000002";

    private const string LowerRun = "51000000-0000-0000-0000-000000000001";

    private const string HigherRun = "52000000-0000-0000-0000-000000000002";

    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    public static Guid BrokenByCreation => Guid.Parse(CreationId);

    public static Guid BrokenById => Guid.Parse(IdId);

    public static void Write(CorpusDbContext context)
    {
        Meeting(context, CreationId, "la reunion del empate por fecha");
        Meeting(context, IdId, "la reunion del empate por id");

        Run(context, CreationId, CreatedLastRun, createdAt: Accepted);
        Run(context, CreationId, CreatedFirstRun, createdAt: Earlier);
        Decision(context, CreationId, CreatedLastRun, CreatedLast);
        Decision(context, CreationId, CreatedFirstRun, "marcaanterior");

        Run(context, IdId, LowerRun, createdAt: Accepted);
        Run(context, IdId, HigherRun, createdAt: Accepted);
        Decision(context, IdId, LowerRun, "marcamenor");
        Decision(context, IdId, HigherRun, HighestId);
    }

    private static void Meeting(CorpusDbContext context, string id, string title) =>
        Sql.Execute(context, $"""
            INSERT INTO meetings (id, title, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
            VALUES ('{id}', '{title}', '{Accepted}', 'multichannel', 'es', 'active', '{Accepted}', '{Accepted}');
            INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
            VALUES ('{id}-0', '{id}', 0, 0, 1000, 0, 'ch0:speaker_0', 'lo que se dijo en la reunion');
            """);

    private static void Run(CorpusDbContext context, string meeting, string run, string createdAt) =>
        Sql.Execute(context, $"""
            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{run}', '{meeting}', 'extract', 'succeeded', 'extract/{run}', '{createdAt}', 1);
            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{run}', '{meeting}', '{run}', 'claude_code', '1', '1', '{Sha256}', '{Accepted}', '{createdAt}');
            """);

    private static void Decision(
        CorpusDbContext context, string meeting, string run, string marker) =>
        Sql.Execute(context, $"""
            INSERT INTO decisions (id, meeting_id, extraction_run_id, statement, ordinal,
                                   utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                   source_artifact_sha256, created_at)
            VALUES ('{run}', '{meeting}', '{run}', 'quedo {Term} {marker}', 0,
                    0, 0, 1000, 'ch0:speaker_0', 'lo que se dijo en la reunion', '{Sha256}', '{Accepted}');
            """);
}
