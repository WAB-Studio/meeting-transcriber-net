using MeetingTranscriber.Domain.Meetings.Settings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusSettingsTests
{
    private static readonly UtcTimestamp Chosen =
        UtcTimestamp.From(new DateTimeOffset(2026, 9, 16, 10, 14, 0, TimeSpan.Zero));

    [Fact]
    public void A_corpus_nobody_has_answered_for_does_nothing_when_a_recording_ends()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        new CorpusSettings(context).WhenARecordingEnds().ShouldBe(PostRecordingAction.DoNothing);
    }

    [Theory]
    [InlineData(PostRecordingAction.DoNothing)]
    [InlineData(PostRecordingAction.Transcribe)]
    [InlineData(PostRecordingAction.TranscribeAndSummarise)]
    public void What_was_settled_is_what_comes_back(PostRecordingAction settled)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).WhenARecordingEnds(settled, Chosen);
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).WhenARecordingEnds().ShouldBe(settled);
    }

    [Fact]
    public void Answering_again_replaces_the_answer_rather_than_adding_one()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            var settings = new CorpusSettings(writing);
            settings.WhenARecordingEnds(PostRecordingAction.TranscribeAndSummarise, Chosen);
            settings.WhenARecordingEnds(PostRecordingAction.Transcribe, Chosen + Duration.FromSeconds(30));
        }

        using var reopened = corpus.Open();

        var stored = reopened.Settings.Single();
        stored.Key.ShouldBe(CorpusSettings.AfterARecordingKey);
        stored.UpdatedAt.ShouldBe(Chosen + Duration.FromSeconds(30));

        new CorpusSettings(reopened).WhenARecordingEnds().ShouldBe(PostRecordingAction.Transcribe);
    }

    [Fact]
    public void A_settings_row_holding_something_this_build_cannot_read_does_nothing()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            writing.Settings.Add(new Setting
            {
                Key = CorpusSettings.AfterARecordingKey,
                Value = "transcribe_and_send_it_to_everybody",
                UpdatedAt = Chosen,
            });

            writing.SaveChanges();
        }

        using var reopened = corpus.Open();

        new CorpusSettings(reopened).WhenARecordingEnds().ShouldBe(PostRecordingAction.DoNothing);
    }

    [Theory]
    [InlineData(PostRecordingAction.DoNothing, "do_nothing")]
    [InlineData(PostRecordingAction.Transcribe, "transcribe")]
    [InlineData(PostRecordingAction.TranscribeAndSummarise, "transcribe_and_summarise")]
    public void The_names_on_disk(PostRecordingAction settled, string stored)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).WhenARecordingEnds(settled, Chosen);
        }

        using var reopened = corpus.Open();
        reopened.Settings.Single().Value.ShouldBe(stored);
    }

    [Fact]
    public void No_model_chosen_reads_as_sonnet()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        new CorpusSettings(context).SummaryModel().ShouldBe(SummaryModel.Sonnet);
    }

    [Theory]
    [InlineData(SummaryModel.Sonnet)]
    [InlineData(SummaryModel.Opus)]
    [InlineData(SummaryModel.Haiku)]
    [InlineData(SummaryModel.Fable)]
    public void A_model_chosen_is_read_back(SummaryModel chosen)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            var settings = new CorpusSettings(writing);

            settings.SummaryModel(SummaryModel.Sonnet == chosen ? SummaryModel.Haiku : SummaryModel.Sonnet, Chosen);
            settings.SummaryModel(chosen, Chosen + Duration.FromSeconds(5));
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).SummaryModel().ShouldBe(chosen);
        reopened.Settings.Count(row => row.Key == CorpusSettings.SummaryModelKey).ShouldBe(1);
    }

    [Fact]
    public void A_stored_model_this_build_cannot_read_is_sonnet()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            writing.Settings.Add(new Setting
            {
                Key = CorpusSettings.SummaryModelKey,
                Value = "gpt_5",
                UpdatedAt = Chosen,
            });

            writing.SaveChanges();
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).SummaryModel().ShouldBe(SummaryModel.Sonnet);
    }

    [Theory]
    [InlineData(SummaryModel.Sonnet, "sonnet")]
    [InlineData(SummaryModel.Opus, "opus")]
    [InlineData(SummaryModel.Haiku, "haiku")]
    [InlineData(SummaryModel.Fable, "fable")]
    public void The_summary_models_names_on_disk(SummaryModel chosen, string stored)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).SummaryModel(chosen, Chosen);
        }

        using var reopened = corpus.Open();
        reopened.Settings.Single().Value.ShouldBe(stored);
    }

    [Fact]
    public void No_effort_chosen_reads_as_high()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        new CorpusSettings(context).SummaryEffort().ShouldBe(SummaryEffort.High);
    }

    [Theory]
    [InlineData(SummaryEffort.High)]
    [InlineData(SummaryEffort.Medium)]
    [InlineData(SummaryEffort.Low)]
    public void An_effort_chosen_is_read_back(SummaryEffort chosen)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            var settings = new CorpusSettings(writing);

            settings.SummaryEffort(SummaryEffort.High == chosen ? SummaryEffort.Low : SummaryEffort.High, Chosen);
            settings.SummaryEffort(chosen, Chosen + Duration.FromSeconds(5));
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).SummaryEffort().ShouldBe(chosen);
        reopened.Settings.Count(row => row.Key == CorpusSettings.SummaryEffortKey).ShouldBe(1);
    }

    [Fact]
    public void A_stored_effort_this_build_cannot_read_is_high()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            writing.Settings.Add(new Setting
            {
                Key = CorpusSettings.SummaryEffortKey,
                Value = "ludicrous",
                UpdatedAt = Chosen,
            });

            writing.SaveChanges();
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).SummaryEffort().ShouldBe(SummaryEffort.High);
    }

    [Theory]
    [InlineData(SummaryEffort.High, "high")]
    [InlineData(SummaryEffort.Medium, "medium")]
    [InlineData(SummaryEffort.Low, "low")]
    public void The_summary_efforts_names_on_disk(SummaryEffort chosen, string stored)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).SummaryEffort(chosen, Chosen);
        }

        using var reopened = corpus.Open();
        reopened.Settings.Single().Value.ShouldBe(stored);
    }

    [Fact]
    public void A_corpus_nobody_has_exported_says_so()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        new CorpusSettings(context).GetLastExport().ShouldBeNull();
    }

    [Fact]
    public void The_last_export_comes_back_after_the_corpus_is_reopened()
    {
        using var corpus = new TemporaryCorpus();
        var made = new LastExport(Chosen, [ExportKind.Audio, ExportKind.HandCorrections], 3, @"C:somewheremeeting-transcriber-export-20260916-101400");

        using (var writing = corpus.OpenMigrated())
        {
            var settings = new CorpusSettings(writing);
            settings.Exported(made with { Meetings = 1 });
            settings.Exported(made);
        }

        using var reopened = corpus.Open();

        reopened.Settings.Single().Key.ShouldBe(CorpusSettings.LastExportKey);
        var last = new CorpusSettings(reopened).GetLastExport().ShouldNotBeNull();
        last.At.ShouldBe(Chosen);
        last.Kinds.ShouldBe(made.Kinds);
        last.Meetings.ShouldBe(3);
        last.Folder.ShouldBe(made.Folder);
    }

    [Fact]
    public void Each_kind_an_export_can_carry_is_stored_under_exactly_this_name()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).Exported(new LastExport(
                Chosen,
                [ExportKind.Audio, ExportKind.Transcripts, ExportKind.Summaries, ExportKind.HandCorrections],
                0,
                "folder"));
        }

        using var reopened = corpus.Open();
        using var stored = System.Text.Json.JsonDocument.Parse(reopened.Settings.Single().Value);

        stored.RootElement.GetProperty("kinds").EnumerateArray().Select(kind => kind.GetString()).ToArray()
            .ShouldBe(["audio", "transcripts", "summaries", "hand_corrections"]);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("{\"kinds\":[\"tapes\"],\"meetings\":1,\"folder\":\"x\"}")]
    [InlineData("{\"kinds\":[\"audio\"],\"meetings\":\"many\",\"folder\":\"x\"}")]
    public void A_last_export_this_build_cannot_read_reads_as_none(string stored)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            writing.Settings.Add(new Setting { Key = CorpusSettings.LastExportKey, Value = stored, UpdatedAt = Chosen });
            writing.SaveChanges();
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).GetLastExport().ShouldBeNull();
    }

    [Fact]
    public void A_word_said_to_be_right_comes_back_after_the_corpus_is_reopened()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).AddCorrectSpelling("Dipgram", Chosen);
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).CorrectSpellings().ShouldBe(["dipgram"]);
    }

    [Fact]
    public void Nobody_having_said_anything_is_right_reads_as_none()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        new CorpusSettings(context).CorrectSpellings().ShouldBeEmpty();
    }

    [Fact]
    public void Saying_a_word_is_right_twice_keeps_it_once()
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            var settings = new CorpusSettings(writing);
            settings.AddCorrectSpelling("Dipgram", Chosen);
            settings.AddCorrectSpelling("dipgram", Chosen + Duration.FromSeconds(30));
            settings.AddCorrectSpelling("Nubeco", Chosen + Duration.FromSeconds(60));
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).CorrectSpellings().ShouldBe(["dipgram", "nubeco"]);
        reopened.Settings.Count(row => row.Key == CorpusSettings.WordsSaidRightKey).ShouldBe(1);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("[1, 2]")]
    [InlineData("[null]")]
    public void A_words_said_right_row_this_build_cannot_read_reads_as_none(string stored)
    {
        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            writing.Settings.Add(new Setting { Key = CorpusSettings.WordsSaidRightKey, Value = stored, UpdatedAt = Chosen });
            writing.SaveChanges();
        }

        using var reopened = corpus.Open();
        new CorpusSettings(reopened).CorrectSpellings().ShouldBeEmpty();
    }

    [Fact]
    public void The_words_said_right_are_stored_under_exactly_this_name()
    {
        CorpusSettings.WordsSaidRightKey.ShouldBe("words-said-right");

        using var corpus = new TemporaryCorpus();

        using (var writing = corpus.OpenMigrated())
        {
            new CorpusSettings(writing).AddCorrectSpelling("dipgram", Chosen);
        }

        using var reopened = corpus.Open();
        reopened.Settings.Single().Key.ShouldBe("words-said-right");
    }
}
