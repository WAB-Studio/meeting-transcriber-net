using System.Text.RegularExpressions;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Knowledge;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Meetings.ActionItems;
using MeetingTranscriber.Domain.Meetings.Classification;
using MeetingTranscriber.Domain.Meetings.Terminology;
using MeetingTranscriber.Domain.Meetings.Voices;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public partial class CorpusNamingTests
{
    private static readonly (object Value, string Stored)[] Names =
    [
        (SourceProfile.Multichannel, "multichannel"),
        (SourceProfile.Diarize, "diarize"),
        (LifecycleState.Active, "active"),
        (LifecycleState.Deleting, "deleting"),
        (LifecycleState.Deleted, "deleted"),
        (JobKind.Capture, "capture"),
        (JobKind.Finalize, "finalize"),
        (JobKind.Transcribe, "transcribe"),
        (JobKind.Extract, "extract"),
        (JobKind.Render, "render"),
        (JobKind.Backup, "backup"),
        (JobState.Pending, "pending"),
        (JobState.Running, "running"),
        (JobState.AwaitingUser, "awaiting_user"),
        (JobState.Succeeded, "succeeded"),
        (JobState.FailedRetryable, "failed_retryable"),
        (JobState.FailedPermanent, "failed_permanent"),
        (JobState.Cancelled, "cancelled"),
        (ArtifactKind.SpoolBlock, "spool_block"),
        (ArtifactKind.Audio, "audio"),
        (ArtifactKind.DeepgramResponse, "deepgram_response"),
        (ArtifactKind.Extraction, "extraction"),
        (ArtifactKind.Manifest, "manifest"),
        (ArtifactKind.Transcript, "transcript"),
        (ArtifactKind.Utterances, "utterances"),
        (ArtifactKind.Summary, "summary"),
        (ArtifactOrigin.Source, "source"),
        (ArtifactOrigin.Derived, "derived"),
        (CaptureMode.OneProgram, "one_program"),
        (CaptureMode.WholeMachine, "whole_machine"),
        (ActionItemState.Open, "open"),
        (ActionItemState.Done, "done"),
        (ActionItemState.Dropped, "dropped"),
        (SpeakerAssignmentSource.Channel, "channel"),
        (SpeakerAssignmentSource.Person, "person"),
        (TerminologyMatchMode.Exact, "exact"),
        (TerminologyMatchMode.IgnoreCase, "ignore_case"),
        (AuditActor.User, "user"),
        (AuditActor.App, "app"),
        (AuditActor.Agent, "agent"),
        (JobFailure.NoKeyOnThisMachine, "no_key_on_this_machine"),
        (JobFailure.KeyRefused, "key_refused"),
        (JobFailure.OutOfCredit, "out_of_credit"),
        (JobFailure.OverItsRate, "over_its_rate"),
        (JobFailure.RequestRefused, "request_refused"),
        (JobFailure.ProviderNotReached, "provider_not_reached"),
        (JobFailure.AudioMissing, "audio_missing"),
        (JobFailure.CorpusRefused, "corpus_refused"),
        (JobFailure.ExtractionRefused, "extraction_refused"),
        (JobFailure.NoSummariserOnThisMachine, "no_summariser_on_this_machine"),
        (JobFailure.SummariserFailed, "summariser_failed"),
        (JobFailure.MemoryFileInTheWay, "memory_file_in_the_way"),
        (ExtractionCondition.NotTheSchema, "not_the_schema"),
        (ExtractionCondition.InputNotAsPrepared, "input_not_as_prepared"),
        (ExtractionCondition.AnotherMeeting, "another_meeting"),
        (ExtractionCondition.SpeakerNotInTheMeeting, "speaker_not_in_the_meeting"),
        (ExtractionCondition.NoEvidence, "no_evidence"),
        (ExtractionCondition.NoSuchTurn, "no_such_turn"),
        (ExtractionCondition.NotTheTurnCited, "not_the_turn_cited"),
        (ExtractionCondition.QuoteNotInTheTurn, "quote_not_in_the_turn"),
        (ExtractionCondition.CitedAgainElsewhere, "cited_again_elsewhere"),

        (NodeKind.Organization, "organization"),
        (NodeKind.Initiative, "initiative"),
        (NodeKind.Topic, "topic"),
        (MeetingNodeRole.WorkOf, "work_of"),
        (MeetingNodeRole.Counterpart, "counterpart"),
        (MeetingNodeRole.About, "about"),
        (MeetingPersonRole.Attended, "attended"),
        (MeetingPersonRole.Subject, "subject"),
    ];

    public static TheoryData<object, string> StoredNames
    {
        get
        {
            var data = new TheoryData<object, string>();
            foreach (var (value, stored) in Names)
            {
                data.Add(value, stored);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(StoredNames))]
    public void An_enum_is_stored_under_exactly_this_name(object value, string expected)
    {
        StoredName(value).ShouldBe(expected);
    }

    [Fact]
    public void The_conventions_that_are_spelled_twice_agree_with_the_domain()
    {
        foreach (var profile in Enum.GetValues<SourceProfile>())
        {
            WireNames<SourceProfile>.Of(profile).ShouldBe(profile.ToWireName());
        }

        foreach (var mode in Enum.GetValues<CaptureMode>())
        {
            WireNames<CaptureMode>.Of(mode).ShouldBe(mode.ToWireName());
        }
    }

    [Fact]
    public void A_meeting_is_stored_under_exactly_these_columns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('meetings');").ShouldBe(
            [
                "id",
                "title",
                "context",
                "started_at",
                "duration_ms",
                "source_profile",
                "language",
                "lifecycle_state",
                "created_at",
                "updated_at",
                "deleted_at",
                "archived_at",
                "audio_removed_at",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void A_summary_put_back_is_stored_under_chosen_at()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('extraction_runs');")
            .ShouldContain("chosen_at");
    }

    [Fact]
    public void A_channel_that_stopped_following_is_stored_under_exactly_these_columns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('capture_source_changes');").ShouldBe(
            ["meeting_id", "at", "channel", "heard", "was_hearing", "device_id", "mode"],
            ignoreOrder: true);
    }

    [Fact]
    public void A_timestamp_that_moves_is_named_for_what_it_records()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('artifacts');").ShouldBe(
            [
                "id",
                "meeting_id",
                "kind",
                "origin",
                "relative_path",
                "byte_size",
                "sha256",
                "confirmed_at",
            ],
            ignoreOrder: true);

        Sql.Strings(context, "SELECT name FROM pragma_table_info('speaker_assignments');").ShouldBe(
            [
                "meeting_id",
                "speaker_label",
                "person_id",
                "assigned_by",
                "assigned_at",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void No_created_at_anywhere_can_be_written_over_a_row_that_exists()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.Open();

        var promised = context.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.GetColumnName() == "created_at")
            .ToArray();

        promised.ShouldNotBeEmpty();
        foreach (var property in promised)
        {
            property.GetAfterSaveBehavior().ShouldBe(
                PropertySaveBehavior.Throw,
                $"{property.DeclaringType.DisplayName()}.{property.Name} can be moved after its row exists");
        }
    }

    [Fact]
    public void Moving_a_created_at_on_a_stored_row_fails_instead_of_being_written()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var person = new CorpusEditingFixture(context, corpus.Root).Editor.Add("Somebody");
        person.CreatedAt = person.UpdatedAt = CorpusEditingFixture.Interviewed;

        Should.Throw<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public void Evidence_keeps_the_column_names_a_citation_is_defined_by()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        foreach (var table in new[] { "decisions", "action_items", "open_questions" })
        {
            var columns = Sql.Strings(context, $"SELECT name FROM pragma_table_info('{table}');");

            columns.ShouldContain("utterance_ordinal");
            columns.ShouldContain("start_ms");
            columns.ShouldContain("end_ms");
            columns.ShouldContain("speaker_label");
            columns.ShouldContain("quoted_text");
            columns.ShouldContain("source_artifact_sha256");
            columns.ShouldNotContain(column => column.StartsWith("evidence", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void A_citation_shares_the_meeting_of_the_claim_it_belongs_to()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        foreach (var table in new[] { "decisions", "action_items", "open_questions" })
        {
            var columns = Sql.Strings(context, $"SELECT name FROM pragma_table_info('{table}');");

            columns.Count(column => column == "meeting_id").ShouldBe(1, table);
        }
    }

    [Fact]
    public void Every_enum_the_model_stores_is_spelled_out_here()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.Open();

        var covered = Names.Select(name => name.Value).ToHashSet();
        var stored = context.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetProperties())
            .Select(property => Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
            .Where(type => type.IsEnum)
            .Where(type => type != typeof(AudioChannel))
            .Distinct();

        foreach (var type in stored)
        {
            foreach (var value in Enum.GetValues(type))
            {
                covered.ShouldContain(value, $"{type.Name}.{value} is stored and spelled out nowhere");
            }
        }
    }

    [Fact]
    public void Every_column_anywhere_is_named_by_the_convention()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var tables = Sql.Strings(
            context,
            $"""
            SELECT name FROM sqlite_master
            WHERE type = 'table'
              AND name NOT LIKE 'sqlite_%'
              AND name NOT LIKE '__EF%'
              AND name <> '{CorpusDatabase.MigrationsHistoryTable}';
            """);

        foreach (var table in tables)
        {
            SnakeCase().IsMatch(table).ShouldBeTrue(table);
            foreach (var column in Sql.Strings(context, $"SELECT name FROM pragma_table_info('{table}');"))
            {
                SnakeCase().IsMatch(column).ShouldBeTrue($"{table}.{column}");
            }
        }
    }

    [Fact]
    public void A_length_is_stored_in_a_column_that_names_its_unit()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('utterances');").ShouldContain("start_ms");
        Sql.Strings(context, "SELECT name FROM pragma_table_info('capture_runs');").ShouldContain("drift_ms");
        Sql.Strings(context, "SELECT name FROM pragma_table_info('meetings');").ShouldContain("duration_ms");
    }

    [Fact]
    public void A_capture_run_is_stored_under_exactly_these_columns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('capture_runs');").ShouldBe(
            [
                "id",
                "meeting_id",
                "started_at",
                "finished_at",
                "others_capture_mode",
                "others_process",
                "me_device_id",
                "me_device_name",
                "sample_rate",
                "channel_count",
                "bits_per_sample",
                "drift_ms",
                "recovered",
                "last_error",
            ],
            ignoreOrder: true);
    }

    [Fact]
    public void A_refused_extraction_is_stored_under_exactly_these_columns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('extraction_refusals');").ShouldBe(
            ["extraction_run_id", "ordinal", "condition", "path", "statement"],
            ignoreOrder: true);
    }

    [Fact]
    public void What_a_meeting_s_turns_came_from_is_stored_under_exactly_these_columns()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        Sql.Strings(context, "SELECT name FROM pragma_table_info('turn_sources');").ShouldBe(
            ["meeting_id", "response_artifact_id", "projected_at"],
            ignoreOrder: true);
    }

    [Theory]
    [InlineData(CaptureMode.WholeMachine, "teams (pid 8124)")]
    [InlineData(CaptureMode.OneProgram, null)]
    public void A_run_cannot_say_it_followed_a_program_and_name_the_wrong_thing(
        CaptureMode mode,
        string? process)
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var at = UtcTimestamp.From(new DateTimeOffset(2026, 8, 20, 9, 41, 7, TimeSpan.Zero));
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Language = "es",
            StartedAt = at,
            SourceProfile = SourceProfile.Multichannel,
            CreatedAt = at,
            UpdatedAt = at,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();

        context.CaptureRuns.Add(new CaptureRun
        {
            Id = Guid.NewGuid(),
            MeetingId = meeting.Id,
            StartedAt = at,
            OthersCaptureMode = mode,
            OthersProcess = process,
            SampleRate = CapturedAudio.SampleRate,
            ChannelCount = CapturedAudio.ChannelCount,
            BitsPerSample = CapturedAudio.BitsPerSample,
        });

        Should.Throw<DbUpdateException>(() => context.SaveChanges())
            .InnerException!.Message.ShouldContain("ck_capture_runs_others_process");
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$")]
    private static partial Regex SnakeCase();

    private static string StoredName(object value) => value switch
    {
        NodeKind kind => WireNames<NodeKind>.Of(kind),
        MeetingNodeRole role => WireNames<MeetingNodeRole>.Of(role),
        MeetingPersonRole role => WireNames<MeetingPersonRole>.Of(role),
        SourceProfile profile => WireNames<SourceProfile>.Of(profile),
        LifecycleState state => WireNames<LifecycleState>.Of(state),
        JobKind kind => WireNames<JobKind>.Of(kind),
        JobState state => WireNames<JobState>.Of(state),
        ArtifactKind kind => WireNames<ArtifactKind>.Of(kind),
        ArtifactOrigin origin => WireNames<ArtifactOrigin>.Of(origin),
        CaptureMode mode => WireNames<CaptureMode>.Of(mode),
        ActionItemState state => WireNames<ActionItemState>.Of(state),
        SpeakerAssignmentSource source => WireNames<SpeakerAssignmentSource>.Of(source),
        TerminologyMatchMode mode => WireNames<TerminologyMatchMode>.Of(mode),
        AuditActor actor => WireNames<AuditActor>.Of(actor),
        JobFailure failure => WireNames<JobFailure>.Of(failure),
        ExtractionCondition condition => WireNames<ExtractionCondition>.Of(condition),
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Add the enum to this switch."),
    };
}
