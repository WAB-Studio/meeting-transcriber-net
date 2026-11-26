using System.Diagnostics;

using MeetingTranscriber.Domain.Artifacts;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio;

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

    public void EnsureThereIsSomethingToDecide()
    {
        if (NothingToDecideYet is null)
        {
            return;
        }

        throw new AudioCaptureException(BeingSaved
            ? $"A save of the recording in '{Folder.FullName}' is running, and it is reading these "
                + "blocks into the meeting right now. A recording being written down is not one to "
                + "decide about yet. Once the save is over — or once whatever is running it is "
                + "gone — keeping it, taking it out and throwing it away are all open again."
            : $"Something is holding the blocks in '{Folder.FullName}' open, which on this machine "
                + $"is a capture writing them: {NothingToDecideYet}, and a meeting that is still "
                + "happening is not one to decide about yet. Once nothing is holding them, keeping "
                + "it, taking it out and throwing it away are all open.");
    }

    public IReadOnlyList<SurvivingSource> Keep()
    {
        EnsureThereIsSomethingToDecide();
        using var reading = ReadingMark.Take(Folder);

        return [.. Sources.Select(Survived)];
    }

    public TakenOut Export(DirectoryInfo into)
    {
        ArgumentNullException.ThrowIfNull(into);
        EnsureThereIsSomethingToDecide();

        using var reading = ReadingMark.Take(Folder);

        var made = UnfinishedRecordings.MakeTheDestination(into);
        var claimed = new List<FileInfo>();
        try
        {
            var exported = new List<ExportedSource>();
            var notMade = new List<SourceWithNoPlayback>();
            var wouldNotRead = new List<SourceThatWouldNotRead>();

            foreach (var source in Sources)
            {
                var wav = new FileInfo(Path.Combine(
                    into.FullName, BlockSpool.PlaybackFor(source.Blocks).Name));

                Claim(wav);
                claimed.Add(wav);
            }

            foreach (var (source, wav) in Sources.Zip(claimed))
            {
                try
                {
                    var replayed = BlockSpool.ToWav(source.Blocks, wav);

                    wav.Refresh();
                    exported.Add(
                        new ExportedSource(source.Channel, wav, replayed.Blocks, replayed.Discarded));
                }
                catch (NoSinglePlaybackException cannot)
                {
                    wav.Refresh();
                    if (wav.Exists)
                    {
                        throw new AudioCaptureException(
                            $"The pour into '{wav.FullName}' stopped where the source changed "
                            + "format, and what it had written is still there. A part of a source "
                            + "under the name of the whole one is worse than no file at all, so "
                            + "nothing of this export is left standing.",
                            cannot);
                    }

                    notMade.Add(new SourceWithNoPlayback(source.Channel, cannot.Message));
                }
                catch (AudioCaptureException unreadable) when (unreadable is not SpoolInUseException)
                {
                    BlockSpool.Erase(wav);
                    wav.Refresh();
                    if (wav.Exists)
                    {
                        throw new AudioCaptureException(
                            $"'{source.Blocks.FullName}' could not be read through and "
                            + $"'{wav.FullName}' could not be taken back, so what stands under that "
                            + "name is not this source's audio. A file under the name of a source "
                            + "is worse than no file at all, so nothing of this export is left "
                            + "standing.",
                            unreadable);
                    }

                    wouldNotRead.Add(new SourceThatWouldNotRead(source.Channel, unreadable.Message));
                }
            }

            return new TakenOut(exported, notMade, wouldNotRead);
        }
        catch
        {
            foreach (var wav in claimed)
            {
                BlockSpool.Erase(wav);
            }

            throw;
        }
        finally
        {
            UnfinishedRecordings.TakeBackWhatWasMade(made);
        }
    }

    public void Discard()
    {
        EnsureThereIsSomethingToDecide();
        UnfinishedRecordings.EnsureRemovable(this);
        UnfinishedRecordings.Remove(this);
    }

    private static void Claim(FileInfo wav)
    {
        try
        {
            using var claim = new FileStream(
                wav.FullName, FileMode.CreateNew, FileAccess.Write, FileShare.None);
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
    internal const int RemovalPatienceMilliseconds = 250;

    private const int AccessDenied = unchecked((int)0x80070005);
    private const int SharingViolation = unchecked((int)0x80070020);

    public static IReadOnlyList<UnfinishedRecording> In(DirectoryInfo root)
    {
        ArgumentNullException.ThrowIfNull(root);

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
        ArgumentNullException.ThrowIfNull(folder);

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
                + "blocks it is reading are not something to throw away while it does. Once the "
                + "save is over — or once the process running it is gone — throwing it away is "
                + "open again.");
        }

        if (ReadingMark.IsHeldIn(recording.Folder))
        {
            throw new AudioCaptureException(
                $"Something on this machine is reading the recording in '{recording.Folder.FullName}' "
                + "right now — a list of what is waiting, a keep, or an export — and blocks somebody is "
                + "reading are not something to throw away underneath them. Once the read is over — or "
                + "once whatever is running it is gone — throwing it away is open again.");
        }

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
                    + $"'{recording.Folder.FullName}'. Something else threw it away while this was "
                    + "being decided about — another window, or an answer typed at a prompt.",
                    gone);
            }
        }
    }

    internal static void Remove(UnfinishedRecording recording)
    {
        var folder = recording.Folder;
        var above = folder.Parent
            ?? throw new AudioCaptureException(
                $"Nothing was removed: there is nothing above '{folder.FullName}', so there is "
                + "nowhere to move it aside to.");

        var aside = new DirectoryInfo(Path.Combine(above.FullName, RecordingFiles.BeingRemovedPrefix + folder.Name));

        MakeTheAsideReady(aside, folder);

        try
        {
            MoveWaitingOutWhoeverHasIt(
                folder, new DirectoryInfo(Path.Combine(aside.FullName, folder.Name)));
        }
        catch
        {
            EraseIfItIsStillEmpty(aside);
            throw;
        }

        ThrowAwayTheCopy(aside, folder);
    }

    public static void RemoveNowTheCorpusHoldsIt(UnfinishedRecording recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        EnsureRemovable(recording);
        Remove(recording);
    }

    public static string? WhatSaysARecordingHappenedIn(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var left = NamesAPressLeaves(folder);
        var spools = SpoolsIn(folder).Select(spool => spool.Name).ToArray();

        foreach (var file in folder.EnumerateFiles())
        {
            if (!Array.Exists(left, one => Named(one.Name, file.Name)))
            {
                return $"'{file.Name}' is in it";
            }

            if (Array.Exists(spools, spool => Named(spool, file.Name))
                && file.Length > BlockSpool.HeaderBytes)
            {
                return $"'{file.Name}' holds what a device handed over";
            }
        }

        return folder.EnumerateDirectories().FirstOrDefault() is { } inside
            ? $"'{inside.Name}' is in it"
            : null;
    }

    public static void EraseWhereNothingWasRecorded(DirectoryInfo folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        if (WhatSaysARecordingHappenedIn(folder) is { } said)
        {
            throw new AudioCaptureException(
                $"Nothing is taken away from '{folder.FullName}': {said}, and a folder holding "
                + "anything a recording left is a recording somebody still has to decide about.");
        }

        foreach (var file in NamesAPressLeaves(folder))
        {
            File.Delete(file.FullName);
        }

        Directory.Delete(folder.FullName);
    }

    private static void MakeTheAsideReady(DirectoryInfo aside, DirectoryInfo folder)
    {
        try
        {
            aside.Refresh();

            if (aside.Exists && aside.EnumerateFileSystemInfos().Any())
            {
                throw new AudioCaptureException(
                    $"Nothing was removed and '{folder.FullName}' was not touched. There is already "
                    + $"a folder at '{aside.FullName}' from an earlier attempt to throw this "
                    + "recording away and it still has something in it. Nothing here takes that "
                    + "away on its own — what is under that name is a recording somebody already "
                    + "said to throw away, so look at what is in it and remove it by hand.");
            }

            aside.Create();
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"Nothing was removed and '{folder.FullName}' was not touched: '{aside.FullName}', "
                + "which is where a removal moves a recording before it takes it away, could not be "
                + $"made ready — {refused.Message}",
                refused);
        }
    }

    private static IOException? WaitingOutWhoeverIsStillReading(Action attempt)
    {
        var clock = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                attempt();
                return null;
            }
            catch (IOException refused) when (SomebodyIsStillReading(refused))
            {
                if (clock.ElapsedMilliseconds >= RemovalPatienceMilliseconds)
                {
                    return refused;
                }

                Thread.Sleep(1);
            }
        }
    }

    private static void MoveWaitingOutWhoeverHasIt(DirectoryInfo from, DirectoryInfo to)
    {
        try
        {
            if (WaitingOutWhoeverIsStillReading(() => Directory.Move(from.FullName, to.FullName))
                is { } refused)
            {
                throw new AudioCaptureException(
                    $"Nothing was removed from '{from.FullName}': something on this machine still "
                    + "has a file in it open, and it was still refusing "
                    + $"{RemovalPatienceMilliseconds} ms later. A recording is thrown away by "
                    + "moving its folder aside first, so a refusal leaves it exactly as it was — "
                    + "every block, the card and the changes beside them are still where they "
                    + "were. Once whatever is reading it lets go, throwing it away is open again.",
                    refused);
            }
        }
        catch (Exception refused) when (refused is IOException or UnauthorizedAccessException)
        {
            throw new AudioCaptureException(
                $"'{from.FullName}' was not moved aside and nothing here removed anything: "
                + refused.Message,
                refused);
        }
    }

    private static void EraseIfItIsStillEmpty(DirectoryInfo folder)
    {
        try
        {
            Directory.Delete(folder.FullName);
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static IReadOnlyList<DirectoryInfo> MakeTheDestination(DirectoryInfo into)
    {
        var missing = new List<DirectoryInfo>();

        for (var level = into; level is not null; level = level.Parent)
        {
            level.Refresh();
            if (level.Exists)
            {
                break;
            }

            missing.Add(level);
        }

        try
        {
            into.Create();
        }
        catch
        {
            TakeBackWhatWasMade(missing);
            throw;
        }

        return missing;
    }

    internal static void TakeBackWhatWasMade(IReadOnlyList<DirectoryInfo> made)
    {
        foreach (var folder in made)
        {
            EraseIfItIsStillEmpty(folder);
        }
    }

    private static void ThrowAwayTheCopy(DirectoryInfo aside, DirectoryInfo folder)
    {
        try
        {
            if (WaitingOutWhoeverIsStillReading(
                () => Directory.Delete(aside.FullName, recursive: true)) is { } refused)
            {
                throw SomeOfItIsStillThere(refused);
            }
        }
        catch (Exception left) when (left is IOException or UnauthorizedAccessException)
        {
            throw SomeOfItIsStillThere(left);
        }

        AudioCaptureException SomeOfItIsStillThere(Exception left) => new(
            $"The recording that was in '{folder.FullName}' is out of the way and nothing offers "
            + $"it any more, but some of its files are still on disk in '{aside.FullName}': "
            + $"{left.Message} Removing that folder by hand is safe.",
            left);
    }

    private static bool SomebodyIsStillReading(IOException refused) =>
        refused.HResult is AccessDenied or SharingViolation;

    private static FileInfo[] NamesAPressLeaves(DirectoryInfo folder) =>
    [
        .. SpoolsIn(folder),
        SpoolManifest.In(folder),
        SpoolChanges.In(folder),
        new FileInfo(Path.Combine(folder.FullName, CaptureMark.FileName)),
        new FileInfo(Path.Combine(folder.FullName, ReadingMark.FileName)),
        new FileInfo(Path.Combine(folder.FullName, SavingMark.FileName)),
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
        var sources = new[] { AudioChannel.Loopback, AudioChannel.Microphone }
            .Select(channel => (Channel: channel, Blocks: BlockSpool.FileFor(folder, channel)))
            .Where(source => source.Blocks.Exists)
            .Select(source => new UnfinishedSource(source.Channel, source.Blocks, source.Blocks.Length))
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
