using MeetingTranscriber.Audio;
using MeetingTranscriber.Recording.Recorder;
using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Infrastructure.Artifacts;
using MeetingTranscriber.Recording;

namespace MeetingTranscriber.Cli.Tests;

/// <summary>
/// The start the application performs after a crash, driven from a prompt: what is waiting in a
/// corpus, and what each of the three choices does about one of them.
/// </summary>
/// <remarks>
/// <para>
/// The sibling suite drives <c>recordings</c> and <c>recover</c>, which are the audio engine's own
/// view — a folder, its blocks, and a file beside them. This one is the product's: a corpus, the
/// meetings the folders belong to, and recovering meaning the meeting rather than a wav.
/// </para>
/// <para>
/// Nothing here opens a device. The corpus and the crash are fabricated through the same calls a
/// recording makes, and every assertion is read back off what the command printed.
/// </para>
/// </remarks>
public sealed class CorpusRecoveryCommandTests : IDisposable
{
    private readonly TemporaryCorpus corpus = new();
    private readonly UtcTimestamp startedAt = UtcTimestamp.Parse("2026-08-18T09:41:07.250Z");

    /// <summary>
    /// The card's own words: listed with their length and what survived. A count of sources and a
    /// size in megabytes are not either of those — three hours caught sparsely and three minutes
    /// caught whole would read the same.
    /// </summary>
    [Fact]
    public void What_is_waiting_says_which_meeting_it_is_how_long_it_is_and_what_survived()
    {
        var meeting = Killed();

        var run = CommandLine.Of("recovery", "--corpus", Root);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("meeting").ShouldBe(meeting.ToString());
        run.Value("started").ShouldBe("2026-08-18T09:41:07.250Z");
        run.Value("length").ShouldBe("0:00:00");
        run.Value("others survived").ShouldStartWith("10 blocks, 0:00:00, 0 ms lost");
        run.Value("others survived").ShouldNotContain("cut off");

        // The microphone is the one the process was killed inside, and what that cost is the last
        // block rather than the meeting.
        run.Value("me survived").ShouldStartWith("9 blocks,");
        run.Value("me survived").ShouldContain("bytes cut off the end");
        run.Value("choices").ShouldBe("keep, export or discard");
    }

    /// <summary>
    /// ISC-126 at the surface a person reads it off. A meeting somebody is in the middle of is on
    /// the list — it is the last thing to hide — and what is open about it is nothing: the three
    /// all read or remove files the capture still holds, so a line naming one of them would be
    /// this list saying a choice was there and the choice failing on a file handle.
    /// </summary>
    [Fact]
    public void A_meeting_still_being_recorded_is_listed_with_none_of_the_three_offered()
    {
        var meeting = Killed();
        using var held = StillRecording(meeting);

        var run = CommandLine.Of("recovery", "--corpus", Root);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("meeting").ShouldBe(meeting.ToString());
        run.Value("length").ShouldBe("it is still being recorded, so its blocks cannot be read yet");

        var choices = run.Value("choices");
        choices.ShouldContain("still being recorded");
        choices.ShouldNotContain("keep");
        choices.ShouldNotContain("export");
        choices.ShouldNotContain("discard");
    }

    /// <summary>
    /// The other half, and the reason the words above are not enough on their own: what the list
    /// says is not open has to be what the command answers when somebody types it anyway. All
    /// three are refused for the meeting still happening, rather than reaching a spool a capture
    /// is holding and coming back about a block file.
    /// </summary>
    [Theory]
    [InlineData("--keep")]
    [InlineData("--export")]
    [InlineData("--discard")]
    public void None_of_the_three_lands_on_a_meeting_that_is_still_being_recorded(string decision)
    {
        var meeting = Killed();
        var into = Path.Combine(Root, "taken out");
        using var held = StillRecording(meeting);

        string[] typed = ["recovery", "--corpus", Root, "--meeting", meeting.ToString(), decision];

        var run = CommandLine.Of(decision is "--export" ? [.. typed, into] : typed);

        run.Code.ShouldBe(ExitCode.Refused, run.Output);
        run.Error.ShouldContain("still being recorded");

        // Not about a file that would not open, and not sending somebody off to one of the other
        // two — they are shut for the same reason this one is.
        run.Error.ShouldNotContain(".blocks");
        run.Error.ShouldNotContain("still open");

        // And it is all still there, undecided: the folder, and no meeting made out of it.
        var folder = CorpusFiles.SpoolFolderFor(corpus.Root, meeting);
        folder.Exists.ShouldBeTrue();
        MeetingAudio.In(folder).Exists.ShouldBeFalse();
        new DirectoryInfo(into).Exists.ShouldBeFalse();
    }

    /// <summary>
    /// ISC-126.1 at the prompt. The window saving a meeting is not this process, and this list
    /// still says what that meeting is — and offers nothing about it, because the blocks it would
    /// read or remove are the ones the save is pouring.
    /// </summary>
    /// <remarks>
    /// It does not read them either, which is the half a listing gets wrong quietly: the length
    /// printed here comes off a pass over every byte, so a list that read through a save would be a
    /// second pour of the same blocks reported as what somebody is deciding on.
    /// </remarks>
    [Fact]
    public void A_meeting_whose_save_is_running_is_listed_with_none_of_the_three_offered()
    {
        var meeting = Killed();
        using var saving = SavingMark.Take(CorpusFiles.SpoolFolderFor(corpus.Root, meeting));

        var run = CommandLine.Of("recovery", "--corpus", Root);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("meeting").ShouldBe(meeting.ToString());
        run.Value("length").ShouldBe("its save is running, so its blocks cannot be read yet");

        var choices = run.Value("choices");
        choices.ShouldContain("its save is running");
        choices.ShouldNotContain("keep");
        choices.ShouldNotContain("export");
        choices.ShouldNotContain("discard");
    }

    /// <summary>
    /// And typed anyway, all three are refused about the save. Discard is the one that matters:
    /// it would remove the folder a finish is halfway through reading.
    /// </summary>
    [Theory]
    [InlineData("--keep")]
    [InlineData("--export")]
    [InlineData("--discard")]
    public void None_of_the_three_lands_on_a_meeting_whose_save_is_running(string decision)
    {
        var meeting = Killed();
        var into = Path.Combine(Root, "taken out");
        var folder = CorpusFiles.SpoolFolderFor(corpus.Root, meeting);
        using var saving = SavingMark.Take(folder);

        string[] typed = ["recovery", "--corpus", Root, "--meeting", meeting.ToString(), decision];

        var run = CommandLine.Of(decision is "--export" ? [.. typed, into] : typed);

        run.Code.ShouldBe(ExitCode.Refused, run.Output);
        run.Error.ShouldContain("save");
        run.Error.ShouldNotContain(".blocks");

        folder.Refresh();
        folder.Exists.ShouldBeTrue();
        MeetingAudio.In(folder).Exists.ShouldBeFalse();
        new DirectoryInfo(into).Exists.ShouldBeFalse();
    }

    /// <summary>
    /// ISC-126.2 at the prompt. A save the process died in the middle of left its mark in the
    /// folder, and every one of the three is open over that meeting again — the recording is not
    /// held out of reach by a file nothing is holding.
    /// </summary>
    [Fact]
    public void A_meeting_whose_save_died_is_offered_again_rather_than_held_by_what_it_left()
    {
        var meeting = Killed();
        var folder = CorpusFiles.SpoolFolderFor(corpus.Root, meeting);
        SavingMark.Take(folder).Dispose();
        Marked(folder).ShouldBeTrue();

        var listed = CommandLine.Of("recovery", "--corpus", Root);

        listed.Code.ShouldBe(ExitCode.Ok, listed.Error);
        listed.Value("choices").ShouldBe("keep, export or discard");

        var kept = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--keep");

        kept.Code.ShouldBe(ExitCode.Ok, kept.Error);

        // The meeting having been made despite a mark nothing was holding, read off the corpus's
        // own copy — the spool's own `audio.wav` is gone with the rest of the folder once the
        // corpus holds it, verified.
        CorpusFiles.Locate(corpus.Root, kept.Value("audio")).Exists.ShouldBeTrue();
        folder.Refresh();
        folder.Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_corpus_with_nothing_waiting_says_so_rather_than_saying_nothing()
    {
        Migrated();

        var run = CommandLine.Of("recovery", "--corpus", Root);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("waiting").ShouldBe("none");
    }

    /// <summary>
    /// ISC-79, at the surface a person meets it. Keeping the recording is the meeting: filed,
    /// hashed and as long as it turned out to be, not a file left beside the blocks.
    /// </summary>
    [Fact]
    public void Keeping_a_recording_leaves_a_meeting_with_its_audio_in_the_corpus()
    {
        var meeting = Killed();

        var run = CommandLine.Of("recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--keep");

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("meeting").ShouldBe(meeting.ToString());
        run.Value("audio").ShouldBe($"meetings/{meeting}/{MeetingAudio.FileName}");
        run.Value("sha256").Length.ShouldBe(64);

        var audio = CorpusFiles.Locate(corpus.Root, run.Value("audio"));
        audio.Exists.ShouldBeTrue(audio.FullName);
        CorpusFiles.Sha256Of(audio).ShouldBe(run.Value("sha256"));

        // ISC-185, at the surface a person meets it: the spool folder is gone once the corpus
        // holds the audio, verified.
        CorpusFiles.SpoolFolderFor(corpus.Root, meeting).Exists.ShouldBeFalse();

        // And it is not waiting any more, which is the difference between a meeting made and a
        // file written: the next start offers nothing.
        CommandLine.Of("recovery", "--corpus", Root).Value("waiting").ShouldBe("none");
    }

    /// <summary>
    /// A listing decides nothing and removes nothing, so a start after a crash leaves a person
    /// exactly what they had whether they decide anything or not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Compared by content and not by length, which is strictly stronger and is what
    /// <c>WaitingRecordingsTests.OnDisk</c> already does for this job.
    /// </para>
    /// <para>
    /// <c>reading.mark</c> is left out of the comparison, and the two marks beside it deliberately
    /// are not: a <c>saving.mark</c> appearing under a listing, or the <c>capture.mark</c>
    /// <see cref="Killed"/> left behind changing under one, would be a serious defect and this is
    /// where it would show. That mark is the press's own, stranded when the press let it go, which
    /// is what a machine that died mid-recording really leaves — so it is in both halves of the
    /// comparison rather than in neither. The listing really does produce the reading
    /// mark — it reads every block of every waiting recording, and that is what the mark says. What
    /// it is not is a decision: it holds no bytes, nothing reads whether it is there, and
    /// <c>docs/corpus.md</c> calls it neither a source nor a derivative. Every byte a person could
    /// lose is still compared.
    /// </para>
    /// </remarks>
    [Fact]
    public void Listing_what_is_waiting_decides_nothing_and_removes_nothing()
    {
        var meeting = Killed();
        var folder = CorpusFiles.SpoolFolderFor(corpus.Root, meeting);

        var before = Contents(folder);

        CommandLine.Of("recovery", "--corpus", Root).Code.ShouldBe(ExitCode.Ok);
        CommandLine.Of("recovery", "--corpus", Root).Code.ShouldBe(ExitCode.Ok);

        Contents(folder).ShouldBe(before);
        ReadingMark.IsHeldIn(folder).ShouldBeFalse("the listing let the folder go");
        MeetingAudio.In(folder).Exists.ShouldBeFalse();
    }

    /// <summary>Every file a listing could lose somebody, by name and by content.</summary>
    private static string[] Contents(DirectoryInfo folder)
    {
        folder.Refresh();

        return
        [
            .. folder.GetFiles()
                .Where(file => !string.Equals(
                    file.Name, ReadingMark.FileName, StringComparison.OrdinalIgnoreCase))
                .Select(file => $"{file.Name} {CorpusFiles.Sha256Of(file)}")
                .Order(StringComparer.Ordinal),
        ];
    }

    [Fact]
    public void Taking_the_audio_out_leaves_the_recording_waiting()
    {
        var meeting = Killed();
        var into = Path.Combine(Root, "taken out");

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--export", into);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        new FileInfo(Path.Combine(into, "loopback.wav")).Exists.ShouldBeTrue();
        new FileInfo(Path.Combine(into, "microphone.wav")).Exists.ShouldBeTrue();

        // Taking it out is not deciding about it: it is still there for somebody to keep.
        CommandLine.Of("recovery", "--corpus", Root).Value("meeting").ShouldBe(meeting.ToString());
    }

    /// <summary>
    /// A microphone somebody swapped mid meeting used to cost the whole export, channel 0's file
    /// included. It costs its own file and a sentence, and the recording is still waiting.
    /// </summary>
    [Fact]
    public void A_source_that_changed_format_costs_its_own_file_and_nothing_else()
    {
        var meeting = Killed(microphoneChangedFormat: true);
        var into = Path.Combine(Root, "taken out");

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--export", into);

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("others taken out").ShouldContain("loopback.wav");
        run.Value("me taken out").ShouldStartWith("not made: ");
        new FileInfo(Path.Combine(into, "loopback.wav")).Exists.ShouldBeTrue();
        new FileInfo(Path.Combine(into, "microphone.wav")).Exists.ShouldBeFalse();

        // Taking it out is still not deciding about it.
        CommandLine.Of("recovery", "--corpus", Root).Value("meeting").ShouldBe(meeting.ToString());
    }

    /// <summary>
    /// A source that is damaged rather than fine costs its own file too, and that is the one that
    /// used to cost the meeting: a corrupt microphone header took the whole export back, including
    /// a <c>loopback.wav</c> that had poured completely and was the only copy of what was said. It
    /// gets a line of its own, in different words from a source that changed format, and an exit
    /// code that is not <see cref="ExitCode.Ok"/> — a channel nobody could read is not something a
    /// script should hear as success.
    /// </summary>
    [Fact]
    public void A_source_that_will_not_read_costs_its_own_file_and_says_so_at_the_prompt()
    {
        var meeting = Killed();
        Corrupt(meeting, AudioChannel.Microphone);
        var into = Path.Combine(Root, "taken out");

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--export", into);

        run.Code.ShouldBe(ExitCode.Refused);
        run.Value("others taken out").ShouldContain("loopback.wav");
        run.Value("me taken out").ShouldStartWith("not read: ");

        var poured = new FileInfo(Path.Combine(into, "loopback.wav"));
        poured.Exists.ShouldBeTrue();
        poured.Length.ShouldBeGreaterThan(0);
        new FileInfo(Path.Combine(into, "microphone.wav")).Exists.ShouldBeFalse();

        // Taking it out is still not deciding about it.
        CommandLine.Of("recovery", "--corpus", Root).Value("meeting").ShouldBe(meeting.ToString());
    }

    /// <summary>
    /// The same guarantee at the prompt the card names, through <c>WaitingRecordings</c> — the path
    /// the drawer takes too. A second window keeping this recording, or a prompt exporting it,
    /// holds a block file open; a discard typed while it does used to take the card and the first
    /// block file before the refusal landed on the second. What is left has to be the recording.
    /// </summary>
    /// <remarks>
    /// The exit code discriminates nothing here and is pinned only because pinning a command's exit
    /// code is the right thing to do at a prompt: <c>Cli.IsRefusal</c> already lists
    /// <see cref="IOException"/>, so a raw one exits <c>ExitCode.Refused</c> too. The three assertions
    /// carrying the proof are the file set, <c>"Nothing was removed"</c> — the old path printed
    /// Windows' own <em>The process cannot access the file…</em> — and the absence of a file name in
    /// it, which Windows' message carries. Do not trim any of the three.
    /// </remarks>
    [Fact]
    public void A_discard_something_is_reading_leaves_the_recording_whole()
    {
        var meeting = Killed();
        var folder = CorpusFiles.SpoolFolderFor(corpus.Root, meeting);

        // A reader and not StillRecording, which opens for writing and would be caught as a capture
        // long before anything is removed. Nothing in the engine can see this one.
        using var reading = BlockSpool.FileFor(folder, AudioChannel.Microphone)
            .Open(FileMode.Open, FileAccess.Read, FileShare.Read);

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--discard");

        run.Code.ShouldBe(ExitCode.Refused, run.Output);
        run.Error.ShouldContain("Nothing was removed");
        run.Error.ShouldNotContain(".blocks");

        folder.Refresh();
        folder.Exists.ShouldBeTrue();
        folder.EnumerateFiles().Select(file => file.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["capture.mark", "loopback.blocks", "manifest.json", "microphone.blocks"]);

        // Still offered, and nothing left beside it.
        CommandLine.Of("recovery", "--corpus", Root).Value("meeting").ShouldBe(meeting.ToString());
        CorpusFiles.SpoolRootIn(corpus.Root).EnumerateDirectories().Select(one => one.Name)
            .ShouldBe([meeting.ToString()]);
    }

    [Fact]
    public void Throwing_one_away_removes_that_recording_and_leaves_the_others()
    {
        var thrown = Killed();
        var kept = Killed();

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", thrown.ToString(), "--discard");

        run.Code.ShouldBe(ExitCode.Ok, run.Error);
        run.Value("thrown away").ShouldBe(CorpusFiles.SpoolFolderFor(corpus.Root, thrown).FullName);
        CorpusFiles.SpoolFolderFor(corpus.Root, thrown).Exists.ShouldBeFalse();
        CommandLine.Of("recovery", "--corpus", Root).Value("meeting").ShouldBe(kept.ToString());
    }

    /// <summary>
    /// Nothing happens to a recording until somebody says which of the three it is. A command that
    /// named one and decided nothing is a line half typed, and one of the three throws it away.
    /// </summary>
    [Fact]
    public void Naming_a_recording_and_deciding_nothing_is_a_misuse()
    {
        var meeting = Killed();

        var run = CommandLine.Of("recovery", "--corpus", Root, "--meeting", meeting.ToString());

        run.Code.ShouldBe(ExitCode.Misused);
        run.Error.ShouldContain("--discard");
        CorpusFiles.SpoolFolderFor(corpus.Root, meeting).Exists.ShouldBeTrue();
    }

    [Fact]
    public void Deciding_two_things_about_a_recording_is_a_misuse()
    {
        var meeting = Killed();

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", meeting.ToString(), "--keep", "--discard");

        run.Code.ShouldBe(ExitCode.Misused);
        run.Error.ShouldContain("only one");
        CorpusFiles.SpoolFolderFor(corpus.Root, meeting).Exists.ShouldBeTrue();
    }

    /// <summary>
    /// A decision with nothing to apply it to. Answering it against whatever happens to be waiting
    /// would throw away a recording nobody named.
    /// </summary>
    [Fact]
    public void Deciding_without_saying_which_recording_is_a_misuse()
    {
        var meeting = Killed();

        var run = CommandLine.Of("recovery", "--corpus", Root, "--discard");

        run.Code.ShouldBe(ExitCode.Misused);
        run.Error.ShouldContain("--meeting");
        CorpusFiles.SpoolFolderFor(corpus.Root, meeting).Exists.ShouldBeTrue();
    }

    [Fact]
    public void A_meeting_nothing_is_waiting_for_is_refused()
    {
        Migrated();

        var run = CommandLine.Of(
            "recovery", "--corpus", Root, "--meeting", Guid.NewGuid().ToString(), "--keep");

        run.Code.ShouldBe(ExitCode.Refused);
        run.Error.ShouldContain("waiting");
    }

    [Fact]
    public void Something_that_is_not_a_meeting_id_is_a_misuse()
    {
        Migrated();

        var run = CommandLine.Of("recovery", "--corpus", Root, "--meeting", "yesterday", "--keep");

        run.Code.ShouldBe(ExitCode.Misused);
        run.Error.ShouldContain("yesterday");
    }

    [Fact]
    public void A_flag_this_command_does_not_read_is_a_misuse()
    {
        Migrated();

        var run = CommandLine.Of("recovery", "--corpus", Root, "--spool", Root);

        run.Code.ShouldBe(ExitCode.Misused);
        run.Error.ShouldContain("--spool");
    }

    public void Dispose() => corpus.Dispose();

    private string Root => corpus.Root.FullName;

    private void Migrated() => corpus.OpenMigrated().Dispose();

    /// <summary>
    /// A meeting recorded up to the moment the machine died: the row, the folder, the card, the
    /// row describing the run, whole blocks, and a last one cut off inside itself.
    /// </summary>
    /// <param name="microphoneChangedFormat">
    /// Whether the microphone was replaced mid meeting by a device handing over another format,
    /// which is one spool holding two stretches and no single file it can be poured into. The
    /// ordinary recording is the other one: whole blocks and a last one cut off inside itself.
    /// </param>
    private Guid Killed(bool microphoneChangedFormat = false)
    {
        using var context = corpus.OpenMigrated();

        using var prepared = MeetingRecordings.Open(context, "es", startedAt);
        var card = new SpoolCard(
            prepared.MeetingId,
            Guid.NewGuid(),
            startedAt,
            CapturedAudio.Profile,
            CaptureMode.WholeMachine,
            [
                new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null),
                new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.0}.jabra"),
            ]);

        SpoolManifest.Write(prepared.Spool, card);
        MeetingRecordings.Began(context, card);

        Spool(prepared.Spool, AudioChannel.Loopback);
        if (microphoneChangedFormat)
        {
            Spools.ThatChangedFormat(prepared.Spool, AudioChannel.Microphone);
        }
        else
        {
            Spool(prepared.Spool, AudioChannel.Microphone);
            CutOffMidBlock(BlockSpool.FileFor(prepared.Spool, AudioChannel.Microphone));
        }

        return prepared.MeetingId;
    }

    /// <summary>
    /// Puts a recording back into the state a meeting in progress leaves it in: the handle a
    /// capture holds on its own spool for as long as the meeting lasts.
    /// </summary>
    /// <remarks>
    /// The same mode <c>SpoolWriter</c> opens with, and not a stricter one. A stand-in that let
    /// nothing else read would be held by a probe a real capture permits, so the day the check is
    /// loosened this would stay green over a recording it no longer notices.
    /// </remarks>
    private FileStream StillRecording(Guid meeting) =>
        BlockSpool.FileFor(CorpusFiles.SpoolFolderFor(corpus.Root, meeting), AudioChannel.Microphone)
            .Open(FileMode.Open, FileAccess.Write, FileShare.Read);

    private static void Spool(DirectoryInfo folder, AudioChannel channel)
    {
        using var writer = SpoolWriter.Create(BlockSpool.FileFor(folder, channel), channel, Spools.Format);
        for (var block = 0; block < 10; block++)
        {
            writer.Write(new CapturePacket(
                channel,
                block * 480L,
                MonotonicInstant.FromTicks((long)Math.Round(10_000d * (block * 10d))),
                new byte[480 * Spools.Format.BytesPerSample]));
        }
    }

    /// <summary>Takes the tail off the way a process being killed mid write takes it off.</summary>
    private static void CutOffMidBlock(FileInfo blocks)
    {
        using var stream = blocks.Open(FileMode.Open, FileAccess.Write);
        stream.SetLength(blocks.Length - 32);
    }

    /// <summary>
    /// Damages a spool's header, which stands in for every way a source can fail to read through —
    /// a header that is not one, a block whose hash is not its bytes, a disk that will not give the
    /// file up — because they all reach the same <c>catch</c> by the same route and none of the
    /// others can be produced on a build agent.
    /// </summary>
    private void Corrupt(Guid meeting, AudioChannel channel)
    {
        var blocks = BlockSpool.FileFor(CorpusFiles.SpoolFolderFor(corpus.Root, meeting), channel);
        using var stream = blocks.Open(FileMode.Open, FileAccess.ReadWrite);
        stream.Position = 16;
        var was = stream.ReadByte();
        stream.Position = 16;
        stream.WriteByte((byte)(was ^ 0xFF));
    }

    /// <summary>
    /// Whether the mark a save writes is lying in this folder. Built here rather than asked of
    /// <see cref="SavingMark"/>, which deliberately answers nothing about the file being there.
    /// </summary>
    private static bool Marked(DirectoryInfo folder) =>
        File.Exists(Path.Combine(folder.FullName, SavingMark.FileName));

}
