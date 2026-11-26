using System.Text;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Infrastructure.Tests.Storage;

using Microsoft.EntityFrameworkCore;

namespace MeetingTranscriber.Infrastructure.Tests.Artifacts;

public class DurableWriteTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 7, 9, 15, 0, TimeSpan.Zero));

    [Fact]
    public void An_artifact_is_recorded_as_exactly_what_ended_up_on_disk()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "transcript.md");

        var artifact = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.Transcript, path, When, "# Reunión\n\nUna línea.\n");

        artifact.RelativePath.ShouldBe(path);
        artifact.Origin.ShouldBe(ArtifactOrigin.Derived);
        artifact.Sha256.Length.ShouldBe(64);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("# Reunión\n\nUna línea.\n");
        EveryRowReReads(context);
    }

    [Fact]
    public void A_finished_write_leaves_nothing_beside_the_artifact()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);

        TestArtifacts.WriteText(
            context,
            meeting,
            ArtifactKind.Transcript,
            CorpusFiles.PathFor(meeting, "transcript.md"),
            When,
            "whatever");

        Files(corpus).ShouldBe([$"meetings/{meeting}/transcript.md"]);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void A_write_cut_while_its_content_is_produced_leaves_nothing_at_all()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "transcript.md");

        Should.Throw<InvalidOperationException>(() => DurableArtifact.Write(
            context, meeting, ArtifactKind.Transcript, path, When, stream =>
            {
                stream.Write(Encoding.UTF8.GetBytes("half a transcript"));
                throw new InvalidOperationException("the renderer gave up");
            }));

        Files(corpus).ShouldBeEmpty();
        context.Artifacts.ShouldBeEmpty();
        EveryRowReReads(context);
    }

    [Fact]
    public void A_write_cut_before_it_is_put_in_place_is_an_unfinished_write_and_no_more()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "transcript.md");

        var staged = StagedArtifact.Stage(
            context,
            meeting,
            ArtifactKind.Transcript,
            path,
            stream => stream.Write(Encoding.UTF8.GetBytes("a whole transcript")));

        CorpusFiles.Locate(corpus.Root, path).Exists.ShouldBeFalse();
        context.Artifacts.ShouldBeEmpty();
        EveryRowReReads(context);

        var findings = ArtifactReconciler.Check(context, verifyContents: false);
        findings.Select(finding => finding.State).ShouldBe([ArtifactState.Unfinished]);
        Files(corpus).ShouldHaveSingleItem().ShouldEndWith(CorpusFiles.UnfinishedSuffix);

        staged.Dispose();
    }

    [Fact]
    public void A_sweep_running_beside_a_write_leaves_the_write_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "transcript.md");

        using var staged = StagedArtifact.Stage(
            context,
            meeting,
            ArtifactKind.Transcript,
            path,
            stream => stream.Write(Encoding.UTF8.GetBytes("a whole transcript")));

        var swept = ArtifactReconciler.Sweep(context);
        swept.Removed.ShouldBeEmpty();
        swept.Left.ShouldHaveSingleItem().ShouldEndWith(CorpusFiles.UnfinishedSuffix);

        staged.Commit(When);

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("a whole transcript");
        Files(corpus).ShouldBe([path]);
        EveryRowReReads(context);
    }

    [Fact]
    public void A_file_already_in_place_is_recorded_with_the_size_and_the_hash_it_was_given()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "audio.wav");
        var file = CorpusFiles.Locate(corpus.Root, path);
        file.Directory!.Create();
        File.WriteAllBytes(file.FullName, [1, 2, 3, 4]);
        var hash = CorpusFiles.Sha256Of(file);

        var artifact = DurableArtifact.Adopt(
            context, meeting, ArtifactKind.Audio, path, file.Length, hash, When);
        context.SaveChanges();

        artifact.RelativePath.ShouldBe(path);
        artifact.Origin.ShouldBe(ArtifactOrigin.Source);
        artifact.ByteSize.ShouldBe(4);
        artifact.Sha256.ShouldBe(hash);
        artifact.ConfirmedAt.ShouldBe(When);
        File.ReadAllBytes(file.FullName).ShouldBe(new byte[] { 1, 2, 3, 4 });
        EveryRowReReads(context);
    }

    [Fact]
    public void Adopting_writes_no_row_of_its_own_until_the_caller_saves()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "audio.wav");
        var file = CorpusFiles.Locate(corpus.Root, path);
        file.Directory!.Create();
        File.WriteAllBytes(file.FullName, [9, 9]);

        DurableArtifact.Adopt(
            context, meeting, ArtifactKind.Audio, path, file.Length, CorpusFiles.Sha256Of(file), When);

        using var reading = corpus.Open();
        reading.Artifacts.ShouldBeEmpty();

        context.SaveChanges();

        using var reopened = corpus.Open();
        reopened.Artifacts.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_write_cut_after_the_file_is_in_place_leaves_a_file_and_no_row()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();

        var unrecorded = Guid.NewGuid();
        var path = CorpusFiles.PathFor(unrecorded, "deepgram.json");

        using var staged = StagedArtifact.Stage(
            context,
            unrecorded,
            ArtifactKind.DeepgramResponse,
            path,
            stream => stream.Write(Encoding.UTF8.GetBytes("{}")));

        Should.Throw<DbUpdateException>(() => staged.Commit(When));

        CorpusFiles.Locate(corpus.Root, path).Exists.ShouldBeTrue();

        using var reopened = corpus.Open();
        reopened.Artifacts.ShouldBeEmpty();
        EveryRowReReads(reopened);

        var findings = ArtifactReconciler.Check(reopened, verifyContents: false);
        findings.Select(finding => finding.State).ShouldBe([ArtifactState.Unrecorded]);
    }

    [Fact]
    public void A_source_is_never_written_over()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "deepgram.json");

        TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":true}");

        Should.Throw<ArtifactException>(() => TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{}"));

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("{\"paid\":true}");
        context.Artifacts.Count().ShouldBe(1);
        Files(corpus).ShouldBe([$"meetings/{meeting}/deepgram.json"]);
        EveryRowReReads(context);
    }

    [Fact]
    public void A_source_whose_file_is_gone_is_still_refused_when_the_corpus_records_other_bytes()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "deepgram.json");

        var paid = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":true}");
        CorpusFiles.Locate(corpus.Root, path).Delete();

        var refused = Should.Throw<ArtifactException>(() => TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":false}"));

        refused.Message.ShouldContain(paid.Sha256[..12]);

        var artifact = context.Artifacts.ShouldHaveSingleItem();
        artifact.Sha256.ShouldBe(paid.Sha256);
        artifact.ByteSize.ShouldBe(paid.ByteSize);
        Files(corpus).ShouldBeEmpty();
    }

    [Fact]
    public void A_source_still_on_disk_is_refused_for_the_file_and_not_for_the_row()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "deepgram.json");

        TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":true}");

        var refused = Should.Throw<ArtifactException>(() => TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":false}"));

        refused.Message.ShouldContain("is already there");
        refused.Message.ShouldNotContain("gone missing");
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("{\"paid\":true}");
        EveryRowReReads(context);
    }

    [Fact]
    public void The_same_source_filed_again_over_a_missing_file_puts_it_back()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "deepgram.json");

        var paid = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":true}");
        CorpusFiles.Locate(corpus.Root, path).Delete();

        var again = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.DeepgramResponse, path, When, "{\"paid\":true}");

        again.Id.ShouldBe(paid.Id);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("{\"paid\":true}");
        context.Artifacts.Count().ShouldBe(1);
        Files(corpus).ShouldBe([$"meetings/{meeting}/deepgram.json"]);
        EveryRowReReads(context);
    }

    [Fact]
    public void The_recovery_card_is_the_source_a_second_write_replaces()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "manifest.json");

        var first = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.Manifest, path, When, "{\"title\":\"before\"}");
        var second = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.Manifest, path, When, "{\"title\":\"after\"}");

        second.Id.ShouldBe(first.Id);
        second.Origin.ShouldBe(ArtifactOrigin.Source);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe("{\"title\":\"after\"}");
        context.Artifacts.Count().ShouldBe(1);
        EveryRowReReads(context);
    }

    [Fact]
    public void A_derivative_is_replaced_and_stays_one_row()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "transcript.md");

        var first = TestArtifacts.WriteText(
            context, meeting, ArtifactKind.Transcript, path, When, "the first rendering");

        var (id, hash) = (first.Id, first.Sha256);

        var second = TestArtifacts.WriteText(
            context,
            meeting,
            ArtifactKind.Transcript,
            path,
            When,
            "the second rendering, with the corrections applied");

        second.Id.ShouldBe(id);
        second.Sha256.ShouldNotBe(hash);
        context.Artifacts.Count().ShouldBe(1);
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, path).FullName)
            .ShouldBe("the second rendering, with the corrections applied");
        EveryRowReReads(context);
    }

    [Fact]
    public void An_empty_artifact_is_still_an_artifact()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);

        var artifact = TestArtifacts.WriteText(
            context,
            meeting,
            ArtifactKind.Summary,
            CorpusFiles.PathFor(meeting, "summary.md"),
            When,
            string.Empty);

        artifact.ByteSize.ShouldBe(0);
        artifact.Sha256.ShouldBe("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
        EveryRowReReads(context);
    }

    [Fact]
    public void What_is_recorded_is_the_hash_of_the_bytes_that_were_written()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var path = CorpusFiles.PathFor(meeting, "audio.wav");
        var audio = new byte[64 * 1024];
        Random.Shared.NextBytes(audio);

        var artifact = DurableArtifact.Write(
            context, meeting, ArtifactKind.Audio, path, When, stream => stream.Write(audio));

        artifact.ByteSize.ShouldBe(audio.Length);
        File.ReadAllBytes(CorpusFiles.Locate(corpus.Root, path).FullName).ShouldBe(audio);
        EveryRowReReads(context);
    }

    [Fact]
    public void A_set_whose_second_destination_cannot_be_taken_leaves_the_first_one_where_it_was()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var transcript = CorpusFiles.PathFor(meeting, "transcript.md");
        var utterances = CorpusFiles.PathFor(meeting, "utterances.jsonl");

        DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, transcript, "the first rendering"),
            (ArtifactKind.Utterances, utterances, "{\"turn\":0}"));
        var recorded = Derived(context);

        using (new FileStream(
            CorpusFiles.Locate(corpus.Root, utterances).FullName,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None))
        {
            Should.Throw<IOException>(() => DurableArtifact.WriteAllText(
                context,
                meeting,
                When,
                (ArtifactKind.Transcript, transcript, "the second rendering"),
                (ArtifactKind.Utterances, utterances, "{\"turn\":1}")));
        }

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript).FullName).ShouldBe("the first rendering");
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, utterances).FullName).ShouldBe("{\"turn\":0}");
        Derived(context).ShouldBe(recorded);
        Files(corpus).ShouldBe([$"meetings/{meeting}/transcript.md", $"meetings/{meeting}/utterances.jsonl"]);
        EveryRowReReads(context);
    }

    [Fact]
    public void A_replace_that_stopped_partway_leaves_a_copy_the_sweep_finishes_with()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var transcript = CorpusFiles.PathFor(meeting, "transcript.md");
        var utterances = CorpusFiles.PathFor(meeting, "utterances.jsonl");

        DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, transcript, "the first rendering"),
            (ArtifactKind.Utterances, utterances, "{\"turn\":0}"));

        CorpusFiles.Locate(corpus.Root, utterances).Delete();
        Directory.CreateDirectory(CorpusFiles.Locate(corpus.Root, utterances).FullName);

        Should.Throw<UnauthorizedAccessException>(() => DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, transcript, "the second rendering"),
            (ArtifactKind.Utterances, utterances, "{\"turn\":1}")));

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript).FullName).ShouldBe("the second rendering");
        var aside = Files(corpus).Where(path => path.EndsWith(CorpusFiles.SupersededSuffix, StringComparison.OrdinalIgnoreCase)).ShouldHaveSingleItem();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, aside).FullName).ShouldBe("the first rendering");
        ArtifactReconciler.Check(context, verifyContents: false)
            .ShouldContain(finding =>
                finding.State == ArtifactState.Superseded && finding.RelativePath == aside);

        var swept = ArtifactReconciler.Sweep(context);
        swept.Removed.ShouldBe([aside]);
        swept.Left.ShouldBeEmpty();
        File.Exists(CorpusFiles.Locate(corpus.Root, aside).FullName).ShouldBeFalse();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript).FullName).ShouldBe("the second rendering");

        ArtifactReconciler.Check(context, verifyContents: false)
            .ShouldNotContain(finding => finding.State == ArtifactState.Superseded);
    }

    [Fact]
    public void A_destination_that_cannot_be_opened_for_writing_is_still_replaced()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var transcript = CorpusFiles.PathFor(meeting, "transcript.md");
        var utterances = CorpusFiles.PathFor(meeting, "utterances.jsonl");

        DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, transcript, "the first rendering"),
            (ArtifactKind.Utterances, utterances, "{\"turn\":0}"));

        var standing = CorpusFiles.Locate(corpus.Root, utterances);
        File.SetAttributes(standing.FullName, FileAttributes.ReadOnly);
        Should.Throw<UnauthorizedAccessException>(
            () => new FileStream(standing.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None));

        DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, transcript, "the second rendering"),
            (ArtifactKind.Utterances, utterances, "{\"turn\":1}"));

        File.ReadAllText(CorpusFiles.Locate(corpus.Root, transcript).FullName).ShouldBe("the second rendering");
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, utterances).FullName).ShouldBe("{\"turn\":1}");
        EveryRowReReads(context);
    }

    [Fact]
    public void A_set_put_in_place_records_every_row_it_wrote()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);

        var written = DurableArtifact.WriteAllText(
            context,
            meeting,
            When,
            (ArtifactKind.Transcript, CorpusFiles.PathFor(meeting, "transcript.md"), "# Reunión\n"),
            (ArtifactKind.Utterances, CorpusFiles.PathFor(meeting, "utterances.jsonl"), "{\"turn\":0}\n"));

        written.Select(artifact => artifact.Kind).ShouldBe([ArtifactKind.Transcript, ArtifactKind.Utterances]);
        written.ShouldAllBe(artifact => artifact.Origin == ArtifactOrigin.Derived);
        context.Artifacts.Count().ShouldBe(2);
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
        EveryRowReReads(context);
    }

    private static void EveryRowReReads(CorpusDbContext context)
    {
        foreach (var artifact in context.Artifacts.AsNoTracking().ToList())
        {
            var file = CorpusFiles.Locate(context.Root, artifact.RelativePath);

            file.Exists.ShouldBeTrue($"{artifact.RelativePath} has a row and no file");
            file.Length.ShouldBe(artifact.ByteSize, $"{artifact.RelativePath} is not the size its row says");
            CorpusFiles.Sha256Of(file).ShouldBe(artifact.Sha256, $"{artifact.RelativePath} is not what its row says");
        }
    }

    private static List<string> Derived(CorpusDbContext context) =>
    [
        .. context.Artifacts.AsNoTracking()
            .Where(artifact => artifact.Origin == ArtifactOrigin.Derived)
            .OrderBy(artifact => artifact.RelativePath)
            .AsEnumerable()
            .Select(artifact => $"{artifact.RelativePath}|{artifact.ByteSize}|{artifact.Sha256}"),
    ];

    private static List<string> Files(TemporaryCorpus corpus) =>
        [.. new[] { CorpusFiles.Meetings, CorpusFiles.Spool }
            .Select(folder => new DirectoryInfo(Path.Combine(corpus.Root.FullName, folder)))
            .Where(folder => folder.Exists)
            .SelectMany(folder => folder.EnumerateFiles("*", SearchOption.AllDirectories))
            .Select(file => CorpusFiles.RelativePathOf(corpus.Root, file))
            .Order(StringComparer.Ordinal)];

    private static Guid Recorded(CorpusDbContext context)
    {
        var meeting = new Meeting
        {
            Id = Guid.NewGuid(),
            Language = "es",
            StartedAt = When,
            SourceProfile = SourceProfile.Multichannel,
            CreatedAt = When,
            UpdatedAt = When,
        };

        context.Meetings.Add(meeting);
        context.SaveChanges();
        return meeting.Id;
    }
}
