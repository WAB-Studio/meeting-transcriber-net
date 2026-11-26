using System.Text;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;
using MeetingTranscriber.Infrastructure.Tests.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Artifacts;

public class ArtifactReconcilerTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 8, 7, 9, 15, 0, TimeSpan.Zero));

    [Fact]
    public void A_corpus_nothing_went_wrong_in_has_nothing_to_report()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");

        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
        ArtifactReconciler.Sweep(context).Removed.ShouldBeEmpty();
    }

    [Fact]
    public void An_unfinished_write_is_named_for_what_it_is_and_swept()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var leftover = Drop(corpus, $"meetings/{meeting}/transcript.md.f00d{CorpusFiles.UnfinishedSuffix}", "half");

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Unfinished);
        finding.RelativePath.ShouldBe(leftover);

        ArtifactReconciler.Sweep(context).Removed.ShouldBe([leftover]);
        ArtifactReconciler.Check(context, verifyContents: false).ShouldBeEmpty();
    }

    [Fact]
    public void A_copy_is_taken_only_where_the_file_that_replaced_it_is_back()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "this rendering");
        var replaced = Aside(corpus, meeting, "transcript.md", "the rendering before this one");
        var missing = Aside(corpus, meeting, "utterances.jsonl", "the turns before these");

        var reported = ArtifactReconciler.Check(context, verifyContents: false);

        reported.Select(finding => finding.RelativePath).ShouldBe([replaced, missing]);
        reported.ShouldAllBe(finding => finding.State == ArtifactState.Superseded);
        reported[0].Detail.ShouldNotBe(
            reported[1].Detail,
            "one wants a rebuild and the other wants nothing, so the report says which");

        var swept = ArtifactReconciler.Sweep(context);

        swept.Removed.ShouldBe([replaced]);
        swept.Left.ShouldBeEmpty();
        File.Exists(CorpusFiles.Locate(corpus.Root, replaced).FullName).ShouldBeFalse();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, missing).FullName)
            .ShouldBe("the turns before these");

        var left = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        left.State.ShouldBe(ArtifactState.Superseded);
        left.RelativePath.ShouldBe(missing);
    }

    [Fact]
    public void A_file_this_corpus_did_not_set_aside_is_not_a_copy_of_anything()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "this rendering");
        var theirs = Drop(
            corpus,
            $"meetings/{meeting}/transcript.md.f00d{CorpusFiles.SupersededSuffix}",
            "somebody else's idea of a backup");

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Unrecorded);
        finding.RelativePath.ShouldBe(theirs);

        ArtifactReconciler.Sweep(context).Removed.ShouldBeEmpty();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, theirs).FullName)
            .ShouldBe("somebody else's idea of a backup");
    }

    [Fact]
    public void A_copy_the_disk_marked_read_only_is_still_taken()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "this rendering");
        var replaced = Aside(corpus, meeting, "transcript.md", "the rendering before this one");
        CorpusFiles.Locate(corpus.Root, replaced).IsReadOnly = true;

        var swept = ArtifactReconciler.Sweep(context);

        swept.Removed.ShouldBe([replaced]);
        swept.Left.ShouldBeEmpty("nothing has it open, so nothing is waiting on anything");
        ArtifactReconciler.Check(context, verifyContents: false).ShouldBeEmpty();
    }

    [Fact]
    public void A_recorded_file_spelled_another_way_is_still_the_file_its_row_names()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var artifact = Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");

        var stored = CorpusFiles.Locate(corpus.Root, artifact.RelativePath);
        File.Move(stored.FullName, Path.Combine(stored.Directory!.FullName, "Transcript.md"));

        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void A_file_with_no_row_is_reported_and_survives_the_sweep()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var orphan = Drop(corpus, $"meetings/{meeting}/deepgram.json", "{\"paid\":true}");

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Unrecorded);
        finding.RelativePath.ShouldBe(orphan);

        ArtifactReconciler.Sweep(context).Removed.ShouldBeEmpty();
        File.ReadAllText(CorpusFiles.Locate(corpus.Root, orphan).FullName).ShouldBe("{\"paid\":true}");
    }

    [Fact]
    public void A_row_whose_file_is_gone_is_the_corpus_claiming_what_it_does_not_have()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var artifact = Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");

        CorpusFiles.Locate(corpus.Root, artifact.RelativePath).Delete();

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Missing);
        finding.RelativePath.ShouldBe(artifact.RelativePath);
    }

    [Fact]
    public void A_file_that_is_not_the_length_its_row_says_is_found_without_hashing_anything()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var artifact = Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");

        File.WriteAllText(CorpusFiles.Locate(corpus.Root, artifact.RelativePath).FullName, "cut");

        ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem()
            .State.ShouldBe(ArtifactState.Changed);
    }

    [Fact]
    public void A_file_the_size_of_its_row_and_not_the_content_of_it_is_found_only_when_asked()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var artifact = Written(context, corpus, meeting, "transcript.md", ArtifactKind.Transcript, "a rendering");

        File.WriteAllText(CorpusFiles.Locate(corpus.Root, artifact.RelativePath).FullName, "a rewriting");

        ArtifactReconciler.Check(context, verifyContents: false).ShouldBeEmpty();
        ArtifactReconciler.Check(context, verifyContents: true).ShouldHaveSingleItem()
            .State.ShouldBe(ArtifactState.Changed);
    }

    [Fact]
    public void Blocks_in_the_spool_with_no_row_are_reported_and_left_alone()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var block = Drop(corpus, $"spool/{meeting}/loopback.blocks", "pcm");

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Spooled);
        finding.RelativePath.ShouldBe(block);

        ArtifactReconciler.Sweep(context).Removed.ShouldBeEmpty();
        CorpusFiles.Locate(corpus.Root, block).Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_spool_block_the_corpus_recorded_is_not_a_loose_one()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);

        TestArtifacts.WriteText(
            context,
            meeting,
            ArtifactKind.SpoolBlock,
            $"{CorpusFiles.Spool}/{meeting}/000001.block",
            When,
            "pcm");

        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    [Fact]
    public void A_spool_folders_own_working_files_are_not_a_recording_to_recover()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);

        var carrying = new[] { "loopback.blocks", "microphone.blocks", "manifest.json", "changes.jsonl", "pauses.jsonl" }
            .Select(name => Drop(corpus, $"spool/{meeting}/{name}", "written"))
            .ToArray();

        foreach (var mark in new[] { "capture.mark", "reading.mark", "saving.mark" })
        {
            Drop(corpus, $"spool/{meeting}/{mark}", string.Empty);
        }

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.Select(finding => finding.RelativePath).ShouldBe(carrying, ignoreOrder: true);
        findings.ShouldAllBe(finding => finding.State == ArtifactState.Spooled);
    }

    [Fact]
    public void The_recording_poured_out_of_the_blocks_is_not_called_one_that_was_never_made()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var blocks = Drop(corpus, $"spool/{meeting}/loopback.blocks", "pcm");
        var poured = Drop(corpus, $"spool/{meeting}/audio.wav", "riff");

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.ShouldAllBe(finding => finding.State == ArtifactState.Spooled);
        var aboutBlocks = findings.Single(finding => finding.RelativePath == blocks).Detail;
        var aboutPoured = findings.Single(finding => finding.RelativePath == poured).Detail;

        aboutPoured.ShouldNotBe(aboutBlocks);
        aboutPoured.ShouldContain("poured out of");
        aboutPoured.ShouldNotContain("only copy");
        aboutBlocks.ShouldContain("only copy of that audio");
    }

    [Fact]
    public void What_a_recording_wrote_about_itself_is_not_called_its_audio()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var card = Drop(corpus, $"spool/{meeting}/manifest.json", "{}");
        var changes = Drop(corpus, $"spool/{meeting}/changes.jsonl", "{}");

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.ShouldAllBe(finding => finding.State == ArtifactState.Spooled);
        var aboutCard = findings.Single(finding => finding.RelativePath == card).Detail;
        var aboutChanges = findings.Single(finding => finding.RelativePath == changes).Detail;

        aboutCard.ShouldContain("holds no audio");
        aboutChanges.ShouldContain("holds no audio");
        aboutCard.ShouldNotContain("only copy");
        aboutChanges.ShouldNotContain("only copy");
        aboutCard.ShouldContain("which meeting");
        aboutChanges.ShouldNotContain("which meeting");
        aboutChanges.ShouldContain("what somebody moved");

        var pauses = Drop(corpus, $"spool/{meeting}/pauses.jsonl", "{}");
        var aboutPauses = ArtifactReconciler.Check(context, verifyContents: false).Single(finding => finding.RelativePath == pauses).Detail;
        aboutPauses.ShouldContain("holds no audio");
        aboutPauses.ShouldNotContain("only copy");
        aboutPauses.ShouldContain("paused");
    }

    [Fact]
    public void A_file_nothing_recorded_is_still_a_file_with_no_row_under_the_spool()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var stray = Drop(corpus, $"spool/{meeting}/notes.txt", "what I have to ask about");

        var finding = ArtifactReconciler.Check(context, verifyContents: false).ShouldHaveSingleItem();
        finding.State.ShouldBe(ArtifactState.Unrecorded);
        finding.RelativePath.ShouldBe(stray);
        finding.Detail.ShouldContain("it may be the only copy");
    }

    [Fact]
    public void A_recording_somebody_threw_away_is_not_reported_at_all()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var thrownBlocks = Drop(corpus, $"spool/.removing-{meeting}/{meeting}/loopback.blocks", "pcm");
        var thrownCard = Drop(corpus, $"spool/.removing-{meeting}/{meeting}/manifest.json", "{}");
        var waiting = Drop(corpus, $"spool/{meeting}/loopback.blocks", "pcm");

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.ShouldHaveSingleItem().RelativePath.ShouldBe(waiting);
        findings.ShouldNotContain(
            finding => finding.RelativePath.Contains(".removing-", StringComparison.Ordinal));

        ArtifactReconciler.Sweep(context).Removed.ShouldBeEmpty();
        CorpusFiles.Locate(corpus.Root, thrownBlocks).Exists.ShouldBeTrue();
        CorpusFiles.Locate(corpus.Root, thrownCard).Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_write_that_never_finished_under_a_discard_is_still_swept()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var thrown = $"spool/.removing-{meeting}/{meeting}";
        var half = Drop(corpus, $"{thrown}/audio.wav{CorpusFiles.UnfinishedSuffix}", "half");

        var back = Drop(corpus, $"{thrown}/loopback.blocks", "pcm");
        var aside = Drop(
            corpus,
            $"{thrown}/loopback.blocks.{Guid.NewGuid():n}{CorpusFiles.SupersededSuffix}",
            "the copy before this one");

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.Single(finding => finding.RelativePath == half)
            .State.ShouldBe(ArtifactState.Unfinished);
        findings.Single(finding => finding.RelativePath == aside)
            .State.ShouldBe(ArtifactState.Superseded);

        findings.ShouldNotContain(finding => finding.RelativePath == back);

        ArtifactReconciler.Sweep(context).Removed.ShouldBe([half, aside], ignoreOrder: true);
        CorpusFiles.Locate(corpus.Root, half).Exists.ShouldBeFalse();
        CorpusFiles.Locate(corpus.Root, aside).Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_file_further_down_than_a_recordings_folder_is_not_one_of_its_files()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        var meeting = Recorded(context);
        var restored = Drop(corpus, $"spool/{meeting}/before-the-reinstall/loopback.blocks", "pcm");
        var loose = Drop(corpus, "spool/audio.wav", "riff");

        var findings = ArtifactReconciler.Check(context, verifyContents: false);

        findings.Select(finding => finding.RelativePath).ShouldBe([loose, restored], ignoreOrder: true);
        findings.ShouldAllBe(finding => finding.State == ArtifactState.Unrecorded);
    }

    [Fact]
    public void The_database_beside_the_artifacts_is_not_one_of_them()
    {
        using var corpus = new TemporaryCorpus();
        using var context = corpus.OpenMigrated();
        Recorded(context);

        File.Exists(corpus.DatabasePath).ShouldBeTrue();
        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();
    }

    private static string Aside(TemporaryCorpus corpus, Guid meeting, string name, string text) =>
        Drop(
            corpus,
            $"{CorpusFiles.PathFor(meeting, name)}.{Guid.NewGuid():n}{CorpusFiles.SupersededSuffix}",
            text);

    private static string Drop(TemporaryCorpus corpus, string relativePath, string text)
    {
        var file = CorpusFiles.Locate(corpus.Root, relativePath);
        file.Directory!.Create();
        File.WriteAllText(file.FullName, text, new UTF8Encoding(false));
        return relativePath;
    }

    private static Artifact Written(
        CorpusDbContext context,
        TemporaryCorpus corpus,
        Guid meeting,
        string name,
        ArtifactKind kind,
        string text) =>
        TestArtifacts.WriteText(
            context, meeting, kind, CorpusFiles.PathFor(meeting, name), When, text);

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
