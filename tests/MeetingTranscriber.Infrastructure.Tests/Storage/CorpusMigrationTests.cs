using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusMigrationTests
{
    private const string BeforeTheIndexes = "20260816220840_OpenQuestionsAndDecisionPositions";

    private const string BeforeTheColumnCameOut = "20261001113503_ASummaryPutBack";

    private const string MeetingId = "11111111-1111-1111-1111-111111111111";
    private const string OtherMeetingId = "99999999-9999-9999-9999-999999999999";
    private const string NodeId = "22222222-2222-2222-2222-222222222222";
    private const string PersonId = "33333333-3333-3333-3333-333333333333";
    private const string JobId = "44444444-4444-4444-4444-444444444444";
    private const string RunId = "55555555-5555-5555-5555-555555555555";
    private const string DecisionId = "66666666-6666-6666-6666-666666666666";
    private const string ActionId = "77777777-7777-7777-7777-777777777777";
    private const string QuestionId = "88888888-8888-8888-8888-888888888888";
    private const string Sha256 = "0000000000000000000000000000000000000000000000000000000000000000";

    private const string When = "2026-03-04T14:00:00.000Z";

    private static readonly string[] ExpectedTables =
    [
        "schema_migrations",
        "meetings",
        "artifacts",
        "capture_runs",
        "capture_source_changes",
        "processing_jobs",
        "transcription_runs",
        "extraction_runs",
        "extraction_refusals",
        "utterances",
        "turn_sources",
        "summaries",
        "decisions",
        "action_items",
        "action_item_progress",
        "nodes",
        "meeting_nodes",
        "templates",
        "template_nodes",
        "template_people",
        "people",
        "affiliations",
        "meeting_people",
        "speaker_assignments",
        "terminology_corrections",
        "settings",
        "audit_events",
    ];

    [Fact]
    public void The_migrations_apply_to_an_empty_corpus()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.Open();

        context.Database.GetAppliedMigrations().ShouldBeEmpty();
        context.Database.Migrate();

        context.Database.GetPendingMigrations().ShouldBeEmpty();
        context.Database.GetAppliedMigrations().Count().ShouldBe(context.Database.GetMigrations().Count());
    }

    [Fact]
    public void Migrating_an_up_to_date_corpus_does_nothing()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Should.NotThrow(() => context.Database.Migrate());
        context.Database.GetPendingMigrations().ShouldBeEmpty();
    }

    [Fact]
    public void The_model_has_nothing_the_migrations_do_not()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Every_table_the_design_names_exists()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var tables = Sql.Strings(context, "SELECT name FROM sqlite_master WHERE type = 'table';");

        foreach (var table in ExpectedTables)
        {
            tables.ShouldContain(table);
        }
    }

    [Fact]
    public void The_history_table_is_the_one_the_design_names()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var tables = Sql.Strings(context, "SELECT name FROM sqlite_master WHERE type = 'table';");

        tables.ShouldContain(CorpusDatabase.MigrationsHistoryTable);
        tables.ShouldNotContain("__EFMigrationsHistory");
    }

    [Fact]
    public void The_transcript_terms_are_there()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM sqlite_master WHERE type = 'table';")
            .ShouldContain("utterances_fts_terms");
    }

    [Fact]
    public void Search_and_its_triggers_are_there_even_though_the_model_cannot_see_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var objects = Sql.Strings(context, "SELECT name FROM sqlite_master WHERE type IN ('table', 'trigger');");

        foreach (var index in new[]
            {
                "utterances_fts", "summaries_fts", "meetings_fts", "nodes_fts",
                "people_fts", "decisions_fts", "action_items_fts", "open_questions_fts",
            })
        {
            objects.ShouldContain(index);
        }

        foreach (var table in new[]
            {
                "utterances", "summaries", "meetings", "nodes",
                "people", "decisions", "action_items", "open_questions",
            })
        {
            foreach (var moment in new[] { "insert", "delete", "update" })
            {
                objects.ShouldContain($"{table}_fts_after_{moment}");
            }
        }
    }

    [Fact]
    public void An_index_that_arrives_after_the_rows_holds_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.Open();

        context.GetService<IMigrator>().Migrate(BeforeTheIndexes);
        SomethingInEveryTableTheNewIndexesCover(context);

        context.Database.Migrate();

        foreach (var (word, source) in new[]
            {
                ("ventanal", SearchSource.Meeting),
                ("higuera", SearchSource.Node),
                ("Ximena", SearchSource.Person),
                ("veredas", SearchSource.Decision),
                ("farolas", SearchSource.Action),
                ("cañerias", SearchSource.Question),
            })
        {
            CorpusSearch.Find(context, word, CorpusSearch.DefaultLimit).ShouldHaveSingleItem(word).Source.ShouldBe(source, word);
        }

        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    [Fact]
    public void A_corpus_behind_this_build_is_brought_up_to_it()
    {
        using var corpus = new TemporaryCorpus();
        using (var behind = corpus.Open())
        {
            behind.GetService<IMigrator>().Migrate(BeforeTheIndexes);
            behind.Database.GetPendingMigrations().ShouldNotBeEmpty();
        }

        CorpusDatabase.ClearPoolsFor(corpus.Root);

        CorpusDatabase.Migrate(corpus.Root);

        using var after = corpus.Open();
        after.Database.GetPendingMigrations().ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_with_no_corpus_in_it_is_left_with_none()
    {
        using var corpus = new TemporaryCorpus();

        CorpusDatabase.Migrate(corpus.Root);

        File.Exists(corpus.DatabasePath).ShouldBeFalse();
    }

    [Fact]
    public void A_meeting_already_in_the_corpus_is_found_after_its_table_is_rebuilt()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.Open();

        context.GetService<IMigrator>().Migrate(BeforeTheColumnCameOut);
        Sql.Execute(context, $"""
            INSERT INTO meetings (id, title, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
            VALUES ('{MeetingId}', 'el almendro', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}'),
                   ('{OtherMeetingId}', 'el limonero', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}');

            DELETE FROM meetings WHERE id = '{MeetingId}';
            """);

        context.Database.Migrate();

        CorpusSearch.Find(context, "limonero", CorpusSearch.DefaultLimit).ShouldHaveSingleItem().Source.ShouldBe(SearchSource.Meeting);
        CorpusSearch.Find(context, "almendro", CorpusSearch.DefaultLimit).ShouldBeEmpty();
        CorpusIntegrity.Check(context).ShouldBeEmpty();
    }

    private static void SomethingInEveryTableTheNewIndexesCover(CorpusDbContext context)
    {
        Sql.Execute(context, $"""
            INSERT INTO meetings (id, title, started_at, source_profile, language, lifecycle_state, created_at, updated_at)
            VALUES ('{MeetingId}', 'la del ventanal', '{When}', 'multichannel', 'es', 'active', '{When}', '{When}');

            INSERT INTO nodes (id, kind, name, depth, parent_id, parent_kind, parent_depth, created_at, updated_at)
            VALUES ('{NodeId}', 'organization', 'higuera', 0, NULL, NULL, NULL, '{When}', '{When}');

            INSERT INTO people (id, display_name, is_me, created_at, updated_at)
            VALUES ('{PersonId}', 'Ximena', 0, '{When}', '{When}');

            INSERT INTO utterances (id, meeting_id, ordinal, start_ms, end_ms, channel, speaker_label, text)
            VALUES ('{MeetingId}-0', '{MeetingId}', 0, 0, 1000, 0, 'ch0:speaker_0', 'algo dicho en voz alta');

            INSERT INTO processing_jobs (id, meeting_id, kind, state, idempotency_key, created_at, attempt)
            VALUES ('{JobId}', '{MeetingId}', 'extract', 'succeeded', 'extract/{MeetingId}', '{When}', 1);

            INSERT INTO extraction_runs (
                id, meeting_id, job_id, provider, prompt_version, schema_version, input_hash, accepted_at, created_at)
            VALUES ('{RunId}', '{MeetingId}', '{JobId}', 'claude_code', '1', '1', '{Sha256}', '{When}', '{When}');

            INSERT INTO decisions (id, meeting_id, extraction_run_id, statement, ordinal,
                                   utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                   source_artifact_sha256, created_at)
            VALUES ('{DecisionId}', '{MeetingId}', '{RunId}', 'arreglamos las veredas', 0,
                    0, 0, 1000, 'ch0:speaker_0', 'algo dicho en voz alta', '{Sha256}', '{When}');

            INSERT INTO action_items (id, meeting_id, extraction_run_id, statement, ordinal,
                                      utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                      source_artifact_sha256, created_at)
            VALUES ('{ActionId}', '{MeetingId}', '{RunId}', 'contar las farolas', 0,
                    0, 0, 1000, 'ch0:speaker_0', 'algo dicho en voz alta', '{Sha256}', '{When}');

            INSERT INTO open_questions (id, meeting_id, extraction_run_id, question, ordinal,
                                        utterance_ordinal, start_ms, end_ms, speaker_label, quoted_text,
                                        source_artifact_sha256, created_at)
            VALUES ('{QuestionId}', '{MeetingId}', '{RunId}', 'quien paga las cañerias', 0,
                    0, 0, 1000, 'ch0:speaker_0', 'algo dicho en voz alta', '{Sha256}', '{When}');
            """);

        Sql.Execute(context, $"""
            INSERT INTO meeting_nodes (meeting_id, node_id, role, created_at)
            VALUES ('{MeetingId}', '{NodeId}', 'work_of', '{When}');

            INSERT INTO meeting_people (meeting_id, person_id, role, created_at)
            VALUES ('{MeetingId}', '{PersonId}', 'attended', '{When}');
            """);
    }
}
