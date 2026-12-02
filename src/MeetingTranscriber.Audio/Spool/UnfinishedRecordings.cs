using System.Diagnostics;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Spool;

public sealed record UnfinishedSource(AudioChannel Channel, FileInfo Blocks, long Bytes);

public sealed record SurvivingSource(
    AudioChannel Channel,
    StreamFormat Format,
    int Blocks,
    Duration Covers,
    Duration Lost,
    long Discarded);

public sealed record ExportedSource(AudioChannel Channel, FileInfo Wav, int Blocks, long Discarded);

public sealed record SourceWithNoPlayback(AudioChannel Channel, string Why);

public sealed record SourceThatWouldNotRead(AudioChannel Channel, string Why);

public sealed record TakenOut(
    IReadOnlyList<ExportedSource> Exported,
    IReadOnlyList<SourceWithNoPlayback> NotMade,
    IReadOnlyList<SourceThatWouldNotRead> WouldNotRead)
{
    public bool Whole => WouldNotRead.Count == 0;
}

// A spool folder a capture left with blocks in it and no finished meeting: what a crash leaves.
// It is offered three answers (keep it into its meeting, export it, discard it), and none of them
// while a capture is still writing it or a save is reading it. The card and changes may be torn;
// the blocks carry their own format, so a folder is never dropped for want of a readable card.
public sealed record UnfinishedRecording(
    DirectoryInfo Folder,
    SpoolCard? Card,
    string? Unreadable,
    bool Running,
    bool BeingSaved,
    IReadOnlyList<UnfinishedSource> Sources,
    IReadOnlyList<SourceChanged> Changed)
{
    public string? NothingToDecideYet =>
        BeingSaved ? "its save is running"
        : Running ? "it is still being recorded"
        : null;

    public void EnsureDecidable()
    {
        if (NothingToDecideYet is null)
        {
            return;
        }

        throw new AudioCaptureException(BeingSaved
            ? $"A save of the recording in '{Folder.FullName}' is running. Once it is over, keeping "
                + "it, taking it out and throwing it away are all open again."
            : $"The recording in '{Folder.FullName}' is still being recorded: something is holding "
                + "its blocks, which on this machine is a capture writing them. Once nothing is "
                + "holding them, keeping it, taking it out and throwing it away are all open.");
    }

    public IReadOnlyList<SurvivingSource> Keep()
    {
        EnsureDecidable();
        using var reading = ReadingMark.Take(Folder);

        return [.. Sources.Select(Survived)];
    }

    public TakenOut Export(DirectoryInfo into)
    {
        EnsureDecidable();

        using var reading = ReadingMark.Take(Folder);
        into.Create();

        // Every name is claimed before any is written, so an export never stops half way over
        // somebody else's file.
        var claimed = Sources
            .Select(source => new FileInfo(Path.Combine(into.FullName, BlockSpool.PlaybackFor(source.Blocks).Name)))
            .ToList();
        try
        {
            claimed.ForEach(Claim);

            var exported = new List<ExportedSource>();
            var notMade = new List<SourceWithNoPlayback>();
            var wouldNotRead = new List<SourceThatWouldNotRead>();

            foreach (var (source, wav) in Sources.Zip(claimed))
            {
                try
                {
                    var replayed = BlockSpool.ToWav(source.Blocks, wav);
                    wav.Refresh();
                    exported.Add(new ExportedSource(source.Channel, wav, replayed.Blocks, replayed.Discarded));
                }
                catch (NoSinglePlaybackException cannot)
                {
                    notMade.Add(new SourceWithNoPlayback(source.Channel, cannot.Message));
                }
                catch (AudioCaptureException unreadable) when (unreadable is not SpoolInUseException)
                {
                    // A spool that would not open never reached ToWav's own cleanup, so the empty
                    // claim is still standing under the source's name: somebody would take it for
                    // the exported audio and throw the only copy away.
                    BlockSpool.Erase(wav);
                    wouldNotRead.Add(new SourceThatWouldNotRead(source.Channel, unreadable.Message));
                }
            }

            return new TakenOut(exported, notMade, wouldNotRead);
        }
        catch
        {
            claimed.ForEach(BlockSpool.Erase);
            throw;
        }
    }

    public void Discard()
    {
        EnsureDecidable();
        UnfinishedRecordings.EnsureRemovable(this);
        UnfinishedRecordings.Remove(this);
    }

    private static void Claim(FileInfo wav)
    {
        try
        {
            using var claim = new FileStream(wav.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        catch (IOException taken) when (File.Exists(wav.FullName))
        {
            throw new AudioCaptureException(
                $"'{wav.FullName}' is already there. A recording taken out of the application is "
                + "not written over another one — name a folder of its own.", taken);
        }
    }

    private SurvivingSource Survived(UnfinishedSource source)
    {
        using var spool = SpoolReader.Open(source.Blocks);
        var tally = new PacketTally(spool.Format);
        var blocks = 0;

        foreach (var packet in spool.Packets())
        {
            tally.Add(packet);
            blocks++;
        }

        return new SurvivingSource(
            spool.Channel, spool.Format, blocks, tally.Covers, tally.Lost, spool.Discarded);
    }
}

public static class UnfinishedRecordings
{
    // Defender or the indexer can hold a just-closed file for longer than a quarter of a second on a
    // busy machine. Past a second the holder is likelier somebody (another window, a prompt), and the
    // app waits on the screen's thread, so saying so beats a longer wait.
    internal const int RemovalPatienceMilliseconds = 1000;

    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);

    public static IReadOnlyList<UnfinishedRecording> In(DirectoryInfo root)
    {
        root.Refresh();
        if (!root.Exists)
        {
            return [];
        }

        return
        [
            .. root.EnumerateDirectories()
                .OrderBy(folder => folder.Name, StringComparer.Ordinal)
                .Select(Found)
                .OfType<UnfinishedRecording>(),
        ];
    }

    public static UnfinishedRecording At(DirectoryInfo folder)
    {
        folder.Refresh();
        if (!folder.Exists)
        {
            throw new AudioCaptureException($"There is no folder at '{folder.FullName}'.");
        }

        return Found(folder)
            ?? throw new AudioCaptureException(
                $"'{folder.FullName}' holds no spool, so there is no recording in it to decide about.");
    }

    internal static void EnsureRemovable(UnfinishedRecording recording)
    {
        if (SavingMark.IsHeldIn(recording.Folder))
        {
            throw new AudioCaptureException(
                $"A save of the recording in '{recording.Folder.FullName}' is running, and the "
                + "blocks it is reading are not thrown away while it does.");
        }

        if (ReadingMark.IsHeldIn(recording.Folder))
        {
            throw new AudioCaptureException(
                $"Something on this machine is reading the recording in '{recording.Folder.FullName}' "
                + "right now — a list of what is waiting, a keep, or an export — and blocks somebody is "
                + "reading are not thrown away underneath them.");
        }

        // Opening each spool again refuses one a capture started writing since it was listed.
        foreach (var source in recording.Sources)
        {
            try
            {
                SpoolReader.Open(source.Blocks).Dispose();
            }
            catch (DirectoryNotFoundException gone)
            {
                throw new AudioCaptureException(
                    $"Nothing was removed: there is no longer a recording in "
                    + $"'{recording.Folder.FullName}'. Something else threw it away meanwhile.",
                    gone);
            }
        }
    }

    // The folder is first renamed aside and only then deleted, so a refusal half way leaves the
    // recording whole where it was, and a delete cut short leaves a folder nothing offers any more.
    internal static void Remove(UnfinishedRecording recording)
    {
        var folder = recording.Folder;
        var aside = new DirectoryInfo(Path.Combine(folder.Parent!.FullName, RecordingFiles.BeingRemovedPrefix + folder.Name));

        try
        {
            aside.Refresh();
            if (aside.Exists && aside.EnumerateFileSystemInfos().Any())
            {
                throw new AudioCaptureException(
                    $"Nothing was removed and '{folder.FullName}' was not touched. '{aside.FullName}' "
                    + "is left from an earlier attempt to throw this recording away and still holds "
                    + "something; look at what is in it and remove it by hand.");
            }

            aside.Create();
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"Nothing was removed and '{folder.FullName}' was not touched: '{aside.FullName}' "
                + $"could not be made ready — {refused.Message}",
                refused);
        }

        try
        {
            if (RetryWhileHeld(() => Directory.Move(folder.FullName, Path.Combine(aside.FullName, folder.Name)))
                is { } refused)
            {
                throw new AudioCaptureException(
                    $"Nothing was removed from '{folder.FullName}': something on this machine still "
                    + $"has a file in it open {RemovalPatienceMilliseconds} ms later. Once it lets go, "
                    + "throwing it away is open again.",
                    refused);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            TryDeleteEmpty(aside);
            throw new AudioCaptureException(
                $"'{folder.FullName}' was not moved aside and nothing was removed: {refused.Message}", refused);
        }
        catch
        {
            TryDeleteEmpty(aside);
            throw;
        }

        Exception? left;
        try
        {
            left = RetryWhileHeld(() => Directory.Delete(aside.FullName, recursive: true));
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            left = refused;
        }

        if (left is not null)
        {
            throw new AudioCaptureException(
                $"The recording that was in '{folder.FullName}' is out of the way and nothing offers "
                + $"it any more, but some of its files are still in '{aside.FullName}': "
                + $"{left.Message} Removing that folder by hand is safe.",
                left);
        }
    }

    public static void RemoveFiled(UnfinishedRecording recording)
    {
        EnsureRemovable(recording);
        Remove(recording);
    }

    // Anything beyond what a press leaves (the card, the marks, header-only spools) says a
    // recording happened, and a folder that holds one is never swept.
    public static string? FindRecordingEvidence(DirectoryInfo folder)
    {
        var left = PressLeftovers(folder);
        var spools = SpoolsIn(folder).Select(spool => spool.Name).ToArray();

        foreach (var file in folder.EnumerateFiles())
        {
            if (!Array.Exists(left, one => Named(one.Name, file.Name)))
            {
                return $"'{file.Name}' is in it";
            }

            if (Array.Exists(spools, spool => Named(spool, file.Name)) && file.Length > BlockSpool.HeaderBytes)
            {
                return $"'{file.Name}' holds what a device handed over";
            }
        }

        return folder.EnumerateDirectories().FirstOrDefault() is { } inside
            ? $"'{inside.Name}' is in it"
            : null;
    }

    public static void EraseUnrecorded(DirectoryInfo folder)
    {
        if (FindRecordingEvidence(folder) is { } said)
        {
            throw new AudioCaptureException(
                $"Nothing is taken away from '{folder.FullName}': {said}, and a folder holding "
                + "anything a recording left is a recording somebody still has to decide about.");
        }

        // A capture's mark is held without delete sharing, so a press that claimed this folder
        // meanwhile makes this throw rather than lose its folder.
        foreach (var file in PressLeftovers(folder))
        {
            File.Delete(file.FullName);
        }

        Directory.Delete(folder.FullName);
    }

    private static IOException? RetryWhileHeld(Action attempt)
    {
        var clock = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                attempt();
                return null;
            }
            catch (IOException refused) when (refused.HResult is AccessDenied or SharingViolation)
            {
                if (clock.ElapsedMilliseconds >= RemovalPatienceMilliseconds)
                {
                    return refused;
                }

                Thread.Sleep(1);
            }
        }
    }

    private static void TryDeleteEmpty(DirectoryInfo folder)
    {
        try
        {
            Directory.Delete(folder.FullName);
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static FileInfo[] PressLeftovers(DirectoryInfo folder) =>
    [
        .. SpoolsIn(folder),
        SpoolManifest.In(folder),
        SpoolChanges.In(folder),
        HeldMark.In(folder, CaptureMark.FileName),
        HeldMark.In(folder, ReadingMark.FileName),
        HeldMark.In(folder, SavingMark.FileName),
    ];

    private static FileInfo[] SpoolsIn(DirectoryInfo folder) =>
    [
        BlockSpool.FileFor(folder, AudioChannel.Loopback),
        BlockSpool.FileFor(folder, AudioChannel.Microphone),
    ];

    private static bool Named(string one, string other) =>
        string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static UnfinishedRecording? Found(DirectoryInfo folder)
    {
        var sources = SpoolsIn(folder)
            .Zip([AudioChannel.Loopback, AudioChannel.Microphone])
            .Where(spool => spool.First.Exists)
            .Select(spool => new UnfinishedSource(spool.Second, spool.First, spool.First.Length))
            .ToArray();

        if (Array.TrueForAll(sources, source => source.Bytes <= BlockSpool.HeaderBytes))
        {
            return null;
        }

        SpoolCard? card = null;
        IReadOnlyList<SourceChanged> changed = [];
        string? unreadable = null;
        try
        {
            card = SpoolManifest.Find(folder);
            changed = SpoolChanges.Find(folder);
        }
        catch (AudioCaptureException torn)
        {
            unreadable = torn.Message;
        }

        return new UnfinishedRecording(
            folder,
            card,
            unreadable,
            Array.Exists(sources, source => BlockSpool.IsStillBeingWritten(source.Blocks)),
            SavingMark.IsHeldIn(folder),
            sources,
            changed);
    }
}
