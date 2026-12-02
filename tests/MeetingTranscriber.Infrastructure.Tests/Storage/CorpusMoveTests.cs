using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Jobs;
using MeetingTranscriber.Domain.Meetings;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Infrastructure.Storage;

namespace MeetingTranscriber.Infrastructure.Tests.Storage;

public class CorpusMoveTests
{
    private static readonly UtcTimestamp When =
        UtcTimestamp.From(new DateTimeOffset(2026, 10, 6, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_moved_corpus_opens_with_every_file_whole()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        var meetings = FillIn(old, meetings: 2);

        var moved = Copy(old.Root, arrived.Root);

        moved.Files.ShouldBe(1 + (2 * 2));
        moved.Bytes.ShouldBeGreaterThan(0);
        CorpusDatabase.HoldsACorpus(arrived.Root).ShouldBeTrue();

        using var context = CorpusDatabase.OpenMigrated(arrived.Root);
        context.Meetings.Select(meeting => meeting.Id).ToList().ShouldBe(meetings, ignoreOrder: true);

        ArtifactReconciler.Check(context, verifyContents: true).ShouldBeEmpty();

        foreach (var artifact in context.Artifacts.ToList())
        {
            CorpusFiles.Sha256Of(CorpusFiles.Locate(arrived.Root, artifact.RelativePath))
                .ShouldBe(artifact.Sha256);
        }

        CorpusDatabase.HoldsACorpus(old.Root).ShouldBeTrue();
        Directory.EnumerateFiles(old.Root.FullName, "*", SearchOption.AllDirectories)
            .Count(path => !path.Contains("corpus.db", StringComparison.Ordinal))
            .ShouldBe(2 * 2);
    }

    [Fact]
    public void What_the_write_ahead_log_still_holds_is_moved_too()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");

        using var held = old.OpenMigrated();
        var meeting = Meeting(held);
        held.SaveChanges();

        File.Exists(CorpusDatabase.PathIn(old.Root) + "-wal").ShouldBeTrue();

        Copy(old.Root, arrived.Root);

        using var context = CorpusDatabase.OpenReadOnly(arrived.Root);
        context.Meetings.Select(row => row.Id).ToList().ShouldBe([meeting]);
    }

    [Fact]
    public void A_file_that_does_not_arrive_whole_undoes_the_move()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 2);

        string damaged;
        using (var context = CorpusDatabase.Open(old.Root))
        {
            damaged = context.Artifacts.First().RelativePath;
        }

        CorpusDatabase.ClearPoolsFor(old.Root);
        File.AppendAllText(CorpusFiles.Locate(old.Root, damaged).FullName, "changed after it was hashed");

        var before = Everything(old.Root);

        Should.Throw<IOException>(() => Copy(old.Root, arrived.Root));

        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
        Everything(old.Root).ShouldBe(before);
    }

    [Fact]
    public void A_copy_not_found_whole_is_never_recorded()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);

        string damaged;
        using (var context = CorpusDatabase.Open(old.Root))
        {
            damaged = context.Artifacts.First().RelativePath;
        }

        CorpusDatabase.ClearPoolsFor(old.Root);
        File.AppendAllText(CorpusFiles.Locate(old.Root, damaged).FullName, "changed after it was hashed");

        var recorded = false;

        Should.Throw<IOException>(
            () => CorpusMove.Copy(
                old.Root,
                arrived.Root,
                whenWhole: () => recorded = true));

        recorded.ShouldBeFalse();
    }

    [Fact]
    public void A_file_the_corpus_records_and_the_folder_does_not_hold_undoes_the_move()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);

        string missing;
        using (var context = CorpusDatabase.Open(old.Root))
        {
            missing = context.Artifacts.First().RelativePath;
        }

        CorpusDatabase.ClearPoolsFor(old.Root);
        File.Delete(CorpusFiles.Locate(old.Root, missing).FullName);

        Should.Throw<IOException>(() => Copy(old.Root, arrived.Root));

        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_with_something_in_it_is_refused()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);
        File.WriteAllText(Path.Combine(arrived.Root.FullName, "somebody's.txt"), "mine");

        Refusal(old.Root, arrived.Root).ShouldBe(CorpusMoveRefusal.NotEmpty);
        File.ReadAllText(Path.Combine(arrived.Root.FullName, "somebody's.txt")).ShouldBe("mine");
    }

    [Fact]
    public void A_folder_an_uninstall_deletes_is_refused()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);
        var packageData = new DirectoryInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages",
            "not-made-" + Guid.NewGuid().ToString("n")));

        Refusal(old.Root, packageData).ShouldBe(CorpusMoveRefusal.InsidePackageData);
        packageData.Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_folder_that_is_not_there_is_refused()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);

        Refusal(old.Root, new DirectoryInfo(Path.Combine(old.Root.FullName, "..", "not-made-" + Guid.NewGuid().ToString("n"))))
            .ShouldBe(CorpusMoveRefusal.NotEmpty);
    }

    [Fact]
    public void A_folder_inside_the_old_one_is_refused()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);
        var inside = old.Root.CreateSubdirectory("inside");

        Refusal(old.Root, inside).ShouldBe(CorpusMoveRefusal.Nested);
        Directory.EnumerateFileSystemEntries(inside.FullName).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(JobState.Pending)]
    [InlineData(JobState.Running)]
    public void Work_that_is_queued_or_running_refuses_the_move(JobState state)
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");

        using (var context = old.OpenMigrated())
        {
            var meeting = Meeting(context);
            var job = ProcessingJob.Queue(
                Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/{Guid.NewGuid()}", When);
            context.ProcessingJobs.Add(job);

            if (state == JobState.Running)
            {
                job.Start(When);
            }

            context.SaveChanges();
        }

        Refusal(old.Root, arrived.Root).ShouldBe(CorpusMoveRefusal.WorkPending);
        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
    }

    [Fact]
    public void Work_that_has_finished_does_not_refuse_the_move()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");

        using (var context = old.OpenMigrated())
        {
            var meeting = Meeting(context);
            var job = ProcessingJob.Queue(
                Guid.NewGuid(), meeting, JobKind.Transcribe, $"{meeting}/{Guid.NewGuid()}", When);
            context.ProcessingJobs.Add(job);
            job.Start(When);
            job.Succeed(When);
            context.SaveChanges();
        }

        Should.NotThrow(() => Copy(old.Root, arrived.Root));
    }

    [Fact]
    public void A_recording_in_the_spool_refuses_the_move()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);
        Directory.CreateDirectory(Path.Combine(CorpusFiles.SpoolRootIn(old.Root).FullName, Guid.NewGuid().ToString()));

        Refusal(old.Root, arrived.Root).ShouldBe(CorpusMoveRefusal.RecordingWaiting);
        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
    }

    [Fact]
    public void A_recording_being_thrown_away_does_not_refuse_the_move_and_is_not_carried()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);
        var leaving = Path.Combine(
            CorpusFiles.SpoolRootIn(old.Root).FullName,
            RecordingFiles.BeingRemovedPrefix + Guid.NewGuid(),
            "one",
            "blocks");
        Directory.CreateDirectory(Path.GetDirectoryName(leaving)!);
        File.WriteAllText(leaving, "going");

        Copy(old.Root, arrived.Root);

        Directory.Exists(CorpusFiles.SpoolRootIn(arrived.Root).FullName).ShouldBeFalse();
    }

    [Fact]
    public void A_write_that_never_finished_is_not_carried()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        var meetings = FillIn(old, meetings: 1);
        var leftover = CorpusFiles.Locate(
            old.Root, $"meetings/{meetings[0]}/transcript.md.f00d{CorpusFiles.UnfinishedSuffix}");
        File.WriteAllText(leftover.FullName, "half");

        Copy(old.Root, arrived.Root);

        Directory.EnumerateFiles(arrived.Root.FullName, "*" + CorpusFiles.UnfinishedSuffix, SearchOption.AllDirectories)
            .ShouldBeEmpty();
    }

    [Fact]
    public void A_folder_that_could_not_be_recorded_is_left_empty()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 1);

        Should.Throw<IOException>(
            () => CorpusMove.Copy(
                old.Root,
                arrived.Root,
                whenWhole: () => throw new IOException("the setting would not write")));

        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
    }

    [Fact]
    public void A_file_that_cannot_be_read_leaves_the_new_folder_empty()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        var meetings = FillIn(old, meetings: 2);

        var held = CorpusFiles.Locate(old.Root, CorpusFiles.PathFor(meetings[1], "transcript.md"));
        using var writing = new FileStream(held.FullName, FileMode.Open, FileAccess.Write, FileShare.None);

        Should.Throw<IOException>(() => Copy(old.Root, arrived.Root));

        Directory.EnumerateFileSystemEntries(arrived.Root.FullName).ShouldBeEmpty();
    }

    [Fact]
    public void A_move_on_its_own_leaves_the_old_copy_whole()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 2);
        var before = Everything(old.Root);

        Copy(old.Root, arrived.Root);

        Everything(old.Root).ShouldBe(before);
    }

    [Fact]
    public async Task Removing_the_old_copy_needs_the_new_one_whole()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 2);
        Copy(old.Root, arrived.Root);

        string damaged;
        using (var context = CorpusDatabase.OpenReadOnly(arrived.Root))
        {
            damaged = context.Artifacts.First().RelativePath;
        }

        CorpusDatabase.ClearPoolsFor(arrived.Root);
        File.AppendAllText(CorpusFiles.Locate(arrived.Root, damaged).FullName, "damaged");

        var before = Everything(old.Root);

        await Should.ThrowAsync<IOException>(() => CorpusMove.RemoveOldCopyAsync(old.Root, arrived.Root));

        old.Root.Refresh();
        old.Root.Exists.ShouldBeTrue();
        Everything(old.Root).ShouldBe(before);
    }

    [Fact]
    public async Task Removing_the_old_copy_leaves_nothing_behind()
    {
        using var old = new CorpusOutsideApplicationData("corpus-move");
        using var arrived = new CorpusOutsideApplicationData("corpus-move");
        FillIn(old, meetings: 2);
        Copy(old.Root, arrived.Root);

        await CorpusMove.RemoveOldCopyAsync(old.Root, arrived.Root);

        Directory.Exists(old.Root.FullName).ShouldBeFalse();
        Directory.EnumerateFileSystemEntries(old.Root.Parent!.FullName)
            .Select(Path.GetFileName)
            .ShouldNotContain(name => name!.StartsWith(RecordingFiles.BeingRemovedPrefix, StringComparison.Ordinal)
                && name.EndsWith(old.Root.Name, StringComparison.Ordinal));

        using var context = CorpusDatabase.OpenReadOnly(arrived.Root);
        context.Meetings.Count().ShouldBe(2);
    }

    private static List<Guid> FillIn(CorpusOutsideApplicationData corpus, int meetings)
    {
        using var context = corpus.OpenMigrated();
        var ids = new List<Guid>();

        for (var made = 0; made < meetings; made++)
        {
            var meeting = Meeting(context);
            context.SaveChanges();

            TestArtifacts.WriteText(
                context, meeting, ArtifactKind.DeepgramResponse,
                CorpusFiles.PathFor(meeting, "deepgram.json"), When, "{\"paid\":\"for\"}");
            TestArtifacts.WriteText(
                context, meeting, ArtifactKind.Transcript,
                CorpusFiles.PathFor(meeting, "transcript.md"), When, "hola, buenas");

            ids.Add(meeting);
        }

        context.SaveChanges();
        CorpusDatabase.ClearPoolsFor(corpus.Root);
        return ids;
    }

    private static Guid Meeting(CorpusDbContext context)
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
        return meeting.Id;
    }

    private static CorpusMoveRefusal Refusal(DirectoryInfo from, DirectoryInfo to) =>
        Should.Throw<CorpusMoveException>(() => Copy(from, to)).Refusal;

    private static CorpusMoveResult Copy(DirectoryInfo from, DirectoryInfo to) =>
        CorpusMove.Copy(from, to, () => { });

    private static List<string> Everything(DirectoryInfo root) =>
        Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories)
            .Where(path => !path.EndsWith("-wal", StringComparison.Ordinal)
                && !path.EndsWith("-shm", StringComparison.Ordinal))
            .Select(path => $"{Path.GetRelativePath(root.FullName, path)}:{new FileInfo(path).Length}")
            .Order(StringComparer.Ordinal)
            .ToList();
}
