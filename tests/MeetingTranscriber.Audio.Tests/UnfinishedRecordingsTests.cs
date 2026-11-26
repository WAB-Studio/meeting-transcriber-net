using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Testing;

namespace MeetingTranscriber.Audio.Tests;

public sealed partial class UnfinishedRecordingsTests : IDisposable
{
    private const int HoldForMilliseconds = 20;

    private static readonly StreamFormat StereoFloat = new(48_000, 2, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private readonly DirectoryInfo root = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public UnfinishedRecordingsTests() => root.Create();

    [Fact]
    public void Every_recording_nobody_stopped_is_found_again_with_what_it_is_and_what_is_in_it()
    {
        var meeting = Recorded("2026-08-15-daily", both: true);
        Recorded("2026-08-15-uno", both: false);
        root.CreateSubdirectory("not-a-recording");

        var waiting = UnfinishedRecordings.In(root);

        waiting.Select(recording => recording.Folder.Name)
            .ShouldBe(["2026-08-15-daily", "2026-08-15-uno"]);

        var daily = waiting[0];
        daily.Card.ShouldNotBeNull().MeetingId.ShouldBe(meeting);
        daily.Sources.Select(source => source.Channel)
            .ShouldBe([AudioChannel.Loopback, AudioChannel.Microphone]);
        daily.Sources.ShouldAllBe(source => source.Bytes > BlockSpool.HeaderBytes);

        waiting[1].Sources.Select(source => source.Channel).ShouldBe([AudioChannel.Loopback]);
    }

    [Fact]
    public void A_recording_whose_channel_was_moved_is_found_again_saying_so()
    {
        var folder = Folder("moved");
        Recorded("moved", both: true);
        SpoolChanges.Append(folder, new SourceChanged(
            UtcTimestamp.Parse("2026-08-15T09:41:31.500Z"),
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));

        var moved = UnfinishedRecordings.In(root).ShouldHaveSingleItem();

        moved.Unreadable.ShouldBeNull();
        moved.Card.ShouldNotBeNull().On(AudioChannel.Loopback).Heard
            .ShouldBe("everything this machine plays");
        moved.Changed.ShouldHaveSingleItem().WasHearing.ShouldBe("teams (pid 8124)");
    }

    [Fact]
    public void A_recording_with_no_card_is_offered_all_the_same()
    {
        Recorded("nameless", both: true, card: false);

        var waiting = UnfinishedRecordings.In(root);

        waiting.Count.ShouldBe(1);
        waiting[0].Card.ShouldBeNull();
        waiting[0].Sources.Count.ShouldBe(2);
    }

    [Fact]
    public void A_recording_whose_card_was_torn_in_half_is_offered_and_takes_no_other_one_with_it()
    {
        Recorded("torn", both: true);
        var whole = Recorded("whole", both: true);
        var card = SpoolManifest.In(Folder("torn"));
        using (var cut = card.Open(FileMode.Open, FileAccess.Write))
        {
            cut.SetLength(card.Length / 2);
        }

        var waiting = UnfinishedRecordings.In(root);

        waiting.Select(recording => recording.Folder.Name).ShouldBe(["torn", "whole"]);
        waiting[0].Card.ShouldBeNull();
        waiting[0].Unreadable.ShouldNotBeNull().ShouldContain(SpoolManifest.FileName);
        waiting[0].Sources.Count.ShouldBe(2);
        waiting[1].Card.ShouldNotBeNull().MeetingId.ShouldBe(whole);
        waiting[1].Unreadable.ShouldBeNull();
    }

    [Fact]
    public void A_recording_whose_changes_are_being_appended_to_is_offered_saying_what_changed()
    {
        Recorded("moving", both: true);
        var whole = Recorded("whole", both: true);
        SpoolChanges.Append(Folder("moving"), new SourceChanged(
            UtcTimestamp.Parse("2026-08-15T09:41:31.500Z"),
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));

        using var moving = new FileStream(
            SpoolChanges.In(Folder("moving")).FullName,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.Read);

        var waiting = UnfinishedRecordings.In(root);

        waiting.Select(recording => recording.Folder.Name).ShouldBe(["moving", "whole"]);
        waiting[0].Unreadable.ShouldBeNull();
        waiting[0].Changed.ShouldHaveSingleItem().WasHearing.ShouldBe("teams (pid 8124)");
        waiting[0].Sources.Count.ShouldBe(2);
        waiting[1].Card.ShouldNotBeNull().MeetingId.ShouldBe(whole);
        waiting[1].Unreadable.ShouldBeNull();
    }

    [Fact]
    public void A_recording_whose_card_was_torn_in_half_can_still_be_decided_about()
    {
        Recorded("torn", both: true);
        File.WriteAllText(SpoolManifest.In(Folder("torn")).FullName, "{ \"meeting\": ");

        UnfinishedRecordings.At(Folder("torn")).Keep().Count.ShouldBe(2);
        Should.NotThrow(() => UnfinishedRecordings.At(Folder("torn")).Discard());
        Folder("torn").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_machine_that_has_never_recorded_has_nothing_waiting()
    {
        UnfinishedRecordings.In(new DirectoryInfo(Path.Combine(root.FullName, "nowhere"))).ShouldBeEmpty();
    }

    [Fact]
    public void A_recording_that_is_kept_says_what_survived_and_is_still_there_afterwards()
    {
        var written = Recorded("daily", both: true);
        var recording = UnfinishedRecordings.At(Folder("daily"));

        var survived = recording.Keep();

        survived.Select(source => source.Channel)
            .ShouldBe([AudioChannel.Loopback, AudioChannel.Microphone]);
        survived[0].Format.ShouldBe(StereoFloat);
        survived[0].Blocks.ShouldBeGreaterThan(0);
        survived[0].Covers.Milliseconds.ShouldBeGreaterThan(0);
        survived.ShouldAllBe(source => source.Discarded == 0);

        SpoolManifest.Find(Folder("daily")).ShouldNotBeNull().MeetingId.ShouldBe(written);
        Folder("daily").EnumerateFiles("*.wav").ShouldBeEmpty();
        recording.Sources.ShouldAllBe(source => source.Blocks.Exists);
    }

    [Fact]
    public void A_recording_that_was_cut_off_is_kept_saying_what_the_cut_cost()
    {
        Recorded("daily", both: true);
        CutOffMidBlock(BlockSpool.FileFor(Folder("daily"), AudioChannel.Microphone));

        var survived = UnfinishedRecordings.At(Folder("daily")).Keep();

        survived[0].Discarded.ShouldBe(0);
        survived[1].Discarded.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void A_recording_whose_audio_is_taken_out_lands_where_it_was_asked_for_and_stays_put()
    {
        Recorded("daily", both: true);
        var into = new DirectoryInfo(Path.Combine(root.FullName, "somewhere else"));

        var taken = UnfinishedRecordings.At(Folder("daily")).Export(into);

        taken.Exported.Select(source => source.Wav.Name).ShouldBe(["loopback.wav", "microphone.wav"]);
        taken.Exported.ShouldAllBe(source => source.Wav.Exists && source.Blocks > 0);
        taken.NotMade.ShouldBeEmpty();
        taken.WouldNotRead.ShouldBeEmpty();
        into.EnumerateFiles("*.blocks").ShouldBeEmpty();

        into.Refresh();
        into.Exists.ShouldBeTrue();
        into.GetFiles().Length.ShouldBe(2);

        Folder("daily").EnumerateFiles("*.blocks").Count().ShouldBe(2);
        SpoolManifest.Find(Folder("daily")).ShouldNotBeNull();
    }

    [Fact]
    public void A_source_that_changed_format_says_so_and_the_other_one_still_comes_out()
    {
        Recorded("daily", both: false);
        SpoolThatChangedFormat(Folder("daily"), AudioChannel.Microphone);
        var into = Folder("taken out");

        var taken = UnfinishedRecordings.At(Folder("daily")).Export(into);

        taken.Exported.Select(source => source.Channel).ShouldBe([AudioChannel.Loopback]);
        taken.Exported[0].Wav.Exists.ShouldBeTrue();
        taken.Exported[0].Blocks.ShouldBeGreaterThan(0);

        taken.NotMade.Select(source => source.Channel).ShouldBe([AudioChannel.Microphone]);
        taken.NotMade[0].Why.ShouldContain("microphone.blocks");
        taken.WouldNotRead.ShouldBeEmpty();

        new FileInfo(Path.Combine(into.FullName, "loopback.wav")).Exists.ShouldBeTrue();
        new FileInfo(Path.Combine(into.FullName, "microphone.wav")).Exists.ShouldBeFalse();

        Folder("daily").EnumerateFiles("*.blocks").Count().ShouldBe(2);
        SpoolManifest.Find(Folder("daily")).ShouldNotBeNull();
    }

    [Fact]
    public void Audio_taken_out_is_never_written_over_audio_already_there()
    {
        Recorded("daily", both: true);
        var into = root.CreateSubdirectory("taken out");
        File.WriteAllBytes(Path.Combine(into.FullName, "microphone.wav"), [1, 2, 3]);

        Should.Throw<AudioCaptureException>(() => UnfinishedRecordings.At(Folder("daily")).Export(into))
            .Message.ShouldContain("microphone.wav");

        into.EnumerateFiles("loopback.wav").ShouldBeEmpty();
    }

    [Fact]
    public void Audio_taken_out_leaves_what_poured_when_a_later_source_cannot_be_read()
    {
        Recorded("daily", both: true);
        Corrupt(BlockSpool.FileFor(Folder("daily"), AudioChannel.Microphone), at: 16);
        var into = Folder("taken out");

        var taken = UnfinishedRecordings.At(Folder("daily")).Export(into);

        taken.Exported.Select(source => source.Channel).ShouldBe([AudioChannel.Loopback]);
        taken.NotMade.ShouldBeEmpty();
        taken.WouldNotRead.Select(source => source.Channel).ShouldBe([AudioChannel.Microphone]);
        taken.WouldNotRead[0].Why.ShouldContain("microphone.blocks");

        into.Refresh();
        into.Exists.ShouldBeTrue();
        into.GetFiles().Select(file => file.Name).ShouldBe(["loopback.wav"]);
        new FileInfo(Path.Combine(into.FullName, "loopback.wav")).Length.ShouldBeGreaterThan(0);

        Folder("daily").EnumerateFiles("*.blocks").Count().ShouldBe(2);
    }

    [Fact]
    public void An_export_that_made_nothing_leaves_an_empty_destination_somebody_already_had()
    {
        Recorded("daily", both: true);
        Corrupt(BlockSpool.FileFor(Folder("daily"), AudioChannel.Loopback), at: 16);
        Corrupt(BlockSpool.FileFor(Folder("daily"), AudioChannel.Microphone), at: 16);
        var into = root.CreateSubdirectory("taken out");

        var taken = UnfinishedRecordings.At(Folder("daily")).Export(into);

        taken.Exported.ShouldBeEmpty();
        taken.WouldNotRead.Count.ShouldBe(2);

        into.Refresh();
        into.Exists.ShouldBeTrue();
        into.GetFiles().ShouldBeEmpty();
    }

    [Fact]
    public void An_export_that_made_nothing_leaves_no_folder_it_had_to_make_on_the_way()
    {
        Recorded("daily", both: true);
        Corrupt(BlockSpool.FileFor(Folder("daily"), AudioChannel.Loopback), at: 16);
        Corrupt(BlockSpool.FileFor(Folder("daily"), AudioChannel.Microphone), at: 16);
        var into = new DirectoryInfo(Path.Combine(root.FullName, "one", "two", "taken out"));

        UnfinishedRecordings.At(Folder("daily")).Export(into).Exported.ShouldBeEmpty();

        new DirectoryInfo(Path.Combine(root.FullName, "one")).Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_destination_the_file_system_refused_partway_leaves_no_level_it_had_made()
    {
        var sibling = Path.Combine(root.FullName, "premise", "held", new string('n', 300));
        Should.Throw<IOException>(() => Directory.CreateDirectory(sibling));
        Directory.Exists(Path.Combine(root.FullName, "premise", "held")).ShouldBeTrue();

        Recorded("daily", both: true);
        var into = new DirectoryInfo(
            Path.Combine(root.FullName, "one", "two", new string('n', 300)));

        Should.Throw<IOException>(() => UnfinishedRecordings.At(Folder("daily")).Export(into));

        new DirectoryInfo(Path.Combine(root.FullName, "one")).Exists.ShouldBeFalse();
    }

    [Fact]
    public void An_export_no_source_could_be_made_from_leaves_no_destination_folder_behind()
    {
        var folder = Folder("only a microphone");
        folder.Create();
        SpoolThatChangedFormat(folder, AudioChannel.Microphone);
        var into = Folder("taken out");

        var taken = UnfinishedRecordings.At(folder).Export(into);

        taken.Exported.ShouldBeEmpty();
        taken.NotMade.Select(source => source.Channel).ShouldBe([AudioChannel.Microphone]);
        taken.WouldNotRead.ShouldBeEmpty();

        into.Refresh();
        into.Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_that_is_thrown_away_is_gone_with_everything_in_it()
    {
        Recorded("daily", both: true);

        UnfinishedRecordings.At(Folder("daily")).Discard();

        Folder("daily").Exists.ShouldBeFalse();
        UnfinishedRecordings.In(root).ShouldBeEmpty();

        root.EnumerateDirectories().ShouldBeEmpty();
    }

    [Fact]
    public void A_recording_a_second_reader_is_holding_is_left_whole_rather_than_half_emptied()
    {
        Recorded("daily", both: true);
        SpoolChanges.Append(Folder("daily"), new SourceChanged(
            UtcTimestamp.Parse("2026-08-15T10:11:00.000Z"),
            AudioChannel.Loopback,
            "everything this machine plays",
            "teams (pid 8124)",
            Mode: CaptureMode.WholeMachine));

        using var reading = Reading(AudioChannel.Microphone);

        var refused = Should.Throw<AudioCaptureException>(
            () => UnfinishedRecordings.At(Folder("daily")).Discard());

        refused.Message.ShouldContain(Folder("daily").FullName);
        refused.Message.ShouldContain("Nothing was removed");
        refused.Message.ShouldNotContain(".blocks");

        Folder("daily").EnumerateFiles().Select(file => file.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["changes.jsonl", "loopback.blocks", "manifest.json", "microphone.blocks"]);

        var still = UnfinishedRecordings.In(root).ShouldHaveSingleItem();
        still.Sources.Count.ShouldBe(2);
        still.Card.ShouldNotBeNull();

        root.EnumerateDirectories().Select(one => one.Name).ShouldBe(["daily"]);
    }

    [Fact]
    public void A_recording_somebody_lets_go_of_is_thrown_away_once_they_do()
    {
        Recorded("daily", both: true);

        using var reading = Reading(AudioChannel.Microphone);

        Should.Throw<IOException>(
            () => Directory.Move(Folder("daily").FullName, Folder("never").FullName));

        Exception? lettingGoFailed = null;
        var letting = new Thread(() =>
        {
            Thread.Sleep(HoldForMilliseconds);

            try
            {
                reading.Dispose();
            }
            catch (Exception failed)
            {
                lettingGoFailed = failed;
            }
        });

        var clock = Stopwatch.StartNew();
        letting.Start();

        try
        {
            UnfinishedRecordings.At(Folder("daily")).Discard();
        }
        finally
        {
            letting.Join();
        }

        lettingGoFailed.ShouldBeNull();

        clock.ElapsedMilliseconds.ShouldBeGreaterThanOrEqualTo(HoldForMilliseconds);

        Folder("daily").Refresh();
        Folder("daily").Exists.ShouldBeFalse();
        root.EnumerateDirectories().ShouldBeEmpty();
    }

    [Fact]
    public void A_recording_somebody_else_threw_away_first_is_said_to_be_gone_rather_than_unfindable()
    {
        Recorded("daily", both: true);
        var recording = UnfinishedRecordings.At(Folder("daily"));

        Folder("daily").Delete(recursive: true);

        var refused = Should.Throw<AudioCaptureException>(recording.Discard);

        refused.Message.ShouldContain(Folder("daily").FullName);
        refused.Message.ShouldContain("Nothing was removed");
        refused.Message.ShouldNotContain(".blocks");
    }

    [Fact]
    public void A_folder_left_over_from_a_removal_that_was_cut_off_is_refused_rather_than_destroyed()
    {
        Recorded("daily", both: true);

        var leftOver = Folder(".removing-daily");
        var inside = leftOver.CreateSubdirectory("daily");
        File.WriteAllText(Path.Combine(inside.FullName, SpoolManifest.FileName), "{}");

        var refused = Should.Throw<AudioCaptureException>(
            () => UnfinishedRecordings.At(Folder("daily")).Discard());

        refused.Message.ShouldContain(leftOver.FullName);
        refused.Message.ShouldContain("by hand");

        Folder("daily").EnumerateFiles().Select(file => file.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["loopback.blocks", "manifest.json", "microphone.blocks"]);

        leftOver.EnumerateDirectories().Select(one => one.Name).ShouldBe(["daily"]);
        inside.EnumerateFiles().ShouldHaveSingleItem();
    }

    [Fact]
    public void An_empty_folder_a_refused_removal_left_does_not_stop_the_next_one()
    {
        Recorded("daily", both: true);
        Folder(".removing-daily").Create();

        UnfinishedRecordings.At(Folder("daily")).Discard();

        root.EnumerateDirectories().ShouldBeEmpty();
    }

    [Fact]
    public void A_recording_somebody_else_is_reading_is_not_thrown_away_under_them()
    {
        Recorded("daily", both: true);

        ReadingMark.Take(Folder("daily")).Dispose();

        var mark = new FileInfo(
            Path.Combine(Folder("daily").FullName, ReadingMark.FileName));
        var before = FolderSnapshot.Of(Folder("daily"));

        using var holder = AnotherProcess.Holding(mark, FileShare.ReadWrite);
        try
        {
            AnotherProcess.HasTakenIt(holder);
            ReadingMark.IsHeldIn(Folder("daily")).ShouldBeTrue();

            var refused = Should.Throw<AudioCaptureException>(
                () => UnfinishedRecordings.At(Folder("daily")).Discard());

            refused.Message.ShouldContain("reading the recording");
            refused.Message.ShouldContain(Folder("daily").FullName);
            refused.Message.ShouldNotContain(".blocks");

            FolderSnapshot.Of(Folder("daily")).ShouldBe(before);
            root.EnumerateDirectories().Select(one => one.Name).ShouldBe(["daily"]);
        }
        finally
        {
            try
            {
                if (!holder.HasExited)
                {
                    holder.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ending) when (
                ending is InvalidOperationException or Win32Exception or AggregateException)
            {
            }

            holder.WaitForExit();
        }

        ReadingMark.IsHeldIn(Folder("daily")).ShouldBeFalse(
            "the mark still reads as held after the only process holding it is gone. Either the "
            + "mark means its existence rather than a handle, which is what this refuses, or "
            + "something else on this machine had the file open for the one instant this was "
            + "asked — IsHeldIn answers 'held' to any IOException, deliberately.");

        UnfinishedRecordings.At(Folder("daily")).Discard();
        Folder("daily").Refresh();
        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_being_read_is_not_thrown_away_under_the_reader()
    {
        Recorded("daily", both: true);
        using var reading = ReadingMark.Take(Folder("daily"));
        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.NothingToDecideYet.ShouldBeNull();
        recording.Keep().Count.ShouldBe(2);
        recording.Export(Folder("out")).Exported.Count.ShouldBe(2);

        var refused = Should.Throw<AudioCaptureException>(recording.Discard);
        refused.Message.ShouldContain("reading the recording");
        refused.Message.ShouldContain(Folder("daily").FullName);
        refused.Message.ShouldNotContain(".blocks");

        Folder("daily").EnumerateFiles("*.blocks").Count().ShouldBe(2);

        SpoolManifest.Find(Folder("daily")).ShouldNotBeNull();

        root.EnumerateDirectories().Select(one => one.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["daily", "out"]);

        reading.Dispose();
        recording.Discard();
        Folder("daily").Refresh();
        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_read_that_ends_leaves_its_mark_behind_holding_nothing()
    {
        Recorded("daily", both: true);
        FolderSnapshot.BeingRead(Folder("daily")).ShouldBeFalse();

        UnfinishedRecordings.At(Folder("daily")).Keep();

        FolderSnapshot.BeingRead(Folder("daily")).ShouldBeTrue();
        ReadingMark.IsHeldIn(Folder("daily")).ShouldBeFalse();

        Recorded("weekly", both: true);
        FolderSnapshot.BeingRead(Folder("weekly")).ShouldBeFalse();

        UnfinishedRecordings.At(Folder("weekly")).Export(Folder("out"));

        FolderSnapshot.BeingRead(Folder("weekly")).ShouldBeTrue();
        ReadingMark.IsHeldIn(Folder("weekly")).ShouldBeFalse();

        Recorded("monthly", both: true);

        Should.Throw<AudioCaptureException>(
            () => UnfinishedRecordings.At(Folder("monthly")).Export(Folder("out")));

        FolderSnapshot.BeingRead(Folder("monthly")).ShouldBeTrue();
        ReadingMark.IsHeldIn(Folder("monthly")).ShouldBeFalse();
    }

    [Fact]
    public void A_mark_left_by_a_read_that_died_leaves_the_recording_decidable()
    {
        Recorded("daily", both: true);
        ReadingMark.Take(Folder("daily")).Dispose();
        FolderSnapshot.BeingRead(Folder("daily"))
            .ShouldBeTrue("the folder has to be carrying the mark for this to be about one");

        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.NothingToDecideYet.ShouldBeNull();
        recording.Keep().Count.ShouldBe(2);
        recording.Export(Folder("out")).Exported.Count.ShouldBe(2);

        recording.Discard();
        Folder("daily").Refresh();
        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_whose_folder_will_not_take_the_mark_is_still_read_and_still_decidable()
    {
        Recorded("daily", both: true);
        Directory.CreateDirectory(
            Path.Combine(Folder("daily").FullName, ReadingMark.FileName));

        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.NothingToDecideYet.ShouldBeNull();
        recording.Keep().Count.ShouldBe(2);
        recording.Export(Folder("out")).Exported.Count.ShouldBe(2);

        ReadingMark.IsHeldIn(Folder("daily")).ShouldBeFalse();
        recording.Discard();
        Folder("daily").Refresh();
        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_thrown_away_under_a_reader_refuses_by_naming_the_folder()
    {
        Recorded("daily", both: true);
        var recording = UnfinishedRecordings.At(Folder("daily"));

        Folder("daily").Delete(recursive: true);

        var refused = Should.Throw<AudioCaptureException>(() => recording.Export(Folder("out")));

        refused.Message.ShouldContain(Folder("daily").FullName);
        refused.Message.ShouldNotContain(".blocks");
        Folder("out").Refresh();
        Folder("out").Exists.ShouldBeFalse();

        Should.Throw<AudioCaptureException>(() => recording.Keep())
            .Message.ShouldContain(Folder("daily").FullName);
    }

    [Fact]
    public void A_folder_a_read_marked_and_nothing_recorded_into_is_still_swept()
    {
        var folder = Folder("daily");
        folder.Create();

        SpoolWriter.Create(
            BlockSpool.FileFor(folder, AudioChannel.Loopback),
            AudioChannel.Loopback,
            StereoFloat).Dispose();

        ReadingMark.Take(folder).Dispose();

        UnfinishedRecordings.WhatSaysARecordingHappenedIn(folder).ShouldBeNull();

        UnfinishedRecordings.EraseWhereNothingWasRecorded(folder);

        folder.Refresh();
        folder.Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_removal_that_did_not_finish_is_named_by_the_sweep_and_taken_away_by_nothing()
    {
        var leftOver = Folder(".removing-daily");
        var inside = leftOver.CreateSubdirectory("daily");
        Spool(inside, AudioChannel.Loopback, StereoFloat);

        UnfinishedRecordings.WhatSaysARecordingHappenedIn(leftOver)
            .ShouldNotBeNull()
            .ShouldContain("daily");

        Should.Throw<AudioCaptureException>(
            () => UnfinishedRecordings.EraseWhereNothingWasRecorded(leftOver));

        leftOver.EnumerateDirectories().ShouldHaveSingleItem();
        inside.EnumerateFiles().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_meeting_still_being_recorded_is_said_to_be_rather_than_offered_as_one_to_decide_about()
    {
        Recorded("daily", both: true);

        using (var writing = Recording(AudioChannel.Loopback))
        {
            UnfinishedRecordings.In(root).ShouldHaveSingleItem().Running.ShouldBeTrue();
            UnfinishedRecordings.At(Folder("daily")).Running.ShouldBeTrue();
        }

        UnfinishedRecordings.In(root).ShouldHaveSingleItem().Running.ShouldBeFalse();
    }

    [Fact]
    public void None_of_the_three_outcomes_lands_on_a_meeting_that_is_still_being_recorded()
    {
        Recorded("daily", both: true);
        var recording = UnfinishedRecordings.At(Folder("daily"));
        using var writing = Recording(AudioChannel.Loopback);

        Should.Throw<AudioCaptureException>(() => recording.Keep()).Message.ShouldContain("still running");
        Should.Throw<AudioCaptureException>(() => recording.Export(Folder("out")))
            .Message.ShouldContain("still running");
        Should.Throw<AudioCaptureException>(recording.Discard).Message.ShouldContain("still running");

        Folder("daily").Exists.ShouldBeTrue();
        Folder("out").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_recording_found_while_it_is_being_written_refuses_the_three_by_naming_the_meeting()
    {
        Recorded("daily", both: true);

        using var writing = Recording(AudioChannel.Loopback);
        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.NothingToDecideYet.ShouldNotBeNull().ShouldContain("still being recorded");

        Refuses(() => recording.Keep());
        Refuses(() => recording.Export(Folder("out")));
        Refuses(recording.Discard);

        Folder("daily").Exists.ShouldBeTrue();

        Folder("out").Exists.ShouldBeFalse();

        void Refuses(Action decision)
        {
            var thrown = Should.Throw<AudioCaptureException>(decision);

            thrown.Message.ShouldContain("still being recorded");
            thrown.Message.ShouldContain(Folder("daily").FullName);
            thrown.Message.ShouldNotContain(".blocks");
        }
    }

    [Fact]
    public void A_recording_still_being_written_is_not_thrown_away()
    {
        Recorded("daily", both: true);
        var recording = UnfinishedRecordings.At(Folder("daily"));

        using var writing = Recording(AudioChannel.Loopback);

        Should.Throw<AudioCaptureException>(recording.Discard).Message.ShouldContain("still running");
        Folder("daily").Exists.ShouldBeTrue();
    }

    [Fact]
    public void None_of_the_three_outcomes_lands_on_a_recording_whose_save_is_running()
    {
        Recorded("daily", both: true);

        using var saving = SavingMark.Take(Folder("daily"));
        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.BeingSaved.ShouldBeTrue();
        recording.NothingToDecideYet.ShouldNotBeNull().ShouldContain("its save is running");

        Refuses(() => recording.Keep());
        Refuses(() => recording.Export(Folder("out")));
        Refuses(recording.Discard);

        Folder("daily").Exists.ShouldBeTrue();
        Folder("daily").EnumerateFiles("*.blocks").Count().ShouldBe(2);
        Folder("out").Exists.ShouldBeFalse();

        void Refuses(Action decision)
        {
            var thrown = Should.Throw<AudioCaptureException>(decision);

            thrown.Message.ShouldContain("save");
            thrown.Message.ShouldContain(Folder("daily").FullName);
            thrown.Message.ShouldNotContain(".blocks");
        }
    }

    [Fact]
    public void A_mark_left_by_a_save_that_died_leaves_the_recording_decidable()
    {
        Recorded("daily", both: true);
        SavingMark.Take(Folder("daily")).Dispose();

        FolderSnapshot.BeingSaved(Folder("daily"))
            .ShouldBeTrue("the folder has to be carrying the mark for this to be about one");

        var recording = UnfinishedRecordings.At(Folder("daily"));

        recording.BeingSaved.ShouldBeFalse();
        recording.NothingToDecideYet.ShouldBeNull();
        recording.Keep().Count.ShouldBe(2);
        recording.Export(Folder("out")).Exported.Count.ShouldBe(2);

        recording.Discard();
        Folder("daily").Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_folder_holding_no_recording_is_refused_rather_than_decided_about()
    {
        var empty = root.CreateSubdirectory("empty");

        Should.Throw<AudioCaptureException>(() => UnfinishedRecordings.At(empty))
            .Message.ShouldContain("no spool");
        Should.Throw<AudioCaptureException>(() => UnfinishedRecordings.At(Folder("nowhere")))
            .Message.ShouldContain("no folder");
    }

    [Fact]
    public void Nothing_but_a_decision_about_one_recording_removes_a_folder()
    {
        (string File, string[] Ways)[] allowed =
        [
            (Path.Combine("MeetingTranscriber.Audio", "UnfinishedRecordings.cs"),
                [DirectoryDelete, DirectoryMove]),

            (Path.Combine("MeetingTranscriber.Recording", "AudioIntake.cs"),
                [DirectoryDelete]),

            (Path.Combine("MeetingTranscriber.Processing", "Export", "CorpusExport.cs"),
                [DirectoryMove]),

            (Path.Combine("MeetingTranscriber.Infrastructure", "Storage", "CorpusMove.cs"),
                [DirectoryDelete, DirectoryMove]),

            (Path.Combine("MeetingTranscriber.Infrastructure", "Meetings", "MeetingRemoval.cs"),
                [DirectoryDelete, DirectoryMove]),

            (Path.Combine("MeetingTranscriber.Processing", "Summaries", "ClaudeCode", "ClaudeCodeSummaryProvider.cs"),
                [DirectoryDelete]),

            (Path.Combine("MeetingTranscriber.Processing", "Summaries", "ClaudeCode", "ClaudeCodeWorkspace.cs"),
                [DirectoryDelete]),
        ];

        var removals = RemovalsInSources();

        var offenders = removals
            .SelectMany(found => found.Ways
                .Where(way => way is DirectoryDelete or DirectoryMove)
                .Where(way => !Array.Exists(
                    allowed,
                    entry => found.Path.EndsWith(entry.File, StringComparison.Ordinal)
                        && entry.Ways.Contains(way, StringComparer.Ordinal)))
                .Select(way => $"{found.Path}: {way}"))
            .Order(StringComparer.Ordinal)
            .Concat(allowed
                .SelectMany(entry => entry.Ways
                    .Where(way => !removals.Any(
                        found => found.Path.EndsWith(entry.File, StringComparison.Ordinal)
                            && found.Ways.Contains(way, StringComparer.Ordinal)))
                    .Select(way => $"{entry.File}: allowed {way} and holds none"))
                .Order(StringComparer.Ordinal))
            .ToList();

        offenders.ShouldBeEmpty(
            "These remove a folder, and a recording's folder is one. Throwing a recording away is "
            + "somebody's decision about one recording, and there is one place it happens. "
            + "Directory.Move is on this list because a recording's folder moved to a name nothing "
            + "looks in has disappeared as surely as one deleted. The other half of a removal is a "
            + "handle — a folder taken or renamed through a DirectoryInfo — and that half is "
            + "Nothing_removes_or_renames_through_a_handle's, which bans it outright rather than "
            + "allowing it anywhere. The ban here is deliberately wider than the rule: it catches "
            + "every directory removal and rename in src/ rather than only a recording's, because a "
            + "sweep over text cannot tell which folder a path is, and one that is not a recording's "
            + "is cheap to argue for. An entry allowed a way its file no longer holds is named too, "
            + "so an exemption cannot outlive the line that earned it — if that is what you are "
            + "reading, the answer is to delete the entry rather than to put a removal back.");
    }

    [Fact]
    public void Nothing_removes_or_renames_through_a_handle()
    {
        var removals = RemovalsInSources();

        removals.ShouldContain(
            found => found.Path.EndsWith("UnfinishedRecordings.cs", StringComparison.Ordinal),
            "This test has no allowed list, so it is green over a clean tree and green over a sweep "
            + "that read nothing, and it cannot tell the two apart on its own. The one decision that "
            + "removes a recording is what it is held against: a sweep that cannot find that file "
            + "has not found src/ either, and every removal guard here is passing over an empty "
            + "list rather than over a repository.");

        var offenders = removals
            .SelectMany(found => found.Ways
                .Where(way => way is HandleDelete or HandleMoveTo)
                .Select(way => $"{found.Path}: {way}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        offenders.ShouldBeEmpty(
            "Delete and MoveTo are never called on a FileInfo or a DirectoryInfo here. A sweep over "
            + "text cannot tell which of the two a handle is, so the spelling that hides it is the "
            + "one this repository does not use — and the sweep above, which is what stands between "
            + "a person and a deleted recording, is only as good as that. Spell it "
            + "File.Delete(path), File.Move(from, to), Directory.Delete(path) or "
            + "Directory.Move(from, to), with the type bare at the head of the expression. What is "
            + "banned is the spelling and not the receiver, because text is all this reads: if what "
            + "tripped it is a method of your own named Delete or MoveTo, or a doc comment citing "
            + "one of these with its parentheses, the answer is to rename it or to cite it without "
            + "them, not to widen this.");
    }

    [Theory]
    [InlineData("Directory.Delete(folder.FullName);", DirectoryDelete)]
    [InlineData("Directory.Delete(aside.FullName, recursive: true);", DirectoryDelete)]
    [InlineData("Directory.Move(from.FullName, to.FullName);", DirectoryMove)]
    [InlineData(@"<see cref=""Directory.Move(string, string)""/>", DirectoryMove)]
    [InlineData("folder.Delete();", HandleDelete)]
    [InlineData("folder.Delete(recursive: true);", HandleDelete)]
    [InlineData("folder.MoveTo(aside.FullName);", HandleMoveTo)]
    [InlineData("new DirectoryInfo(path).Delete();", HandleDelete)]
    [InlineData("destination.Directory!.Delete();", HandleDelete)]
    [InlineData("audio.Directory.Delete();", HandleDelete)]
    [InlineData("System.IO.Directory.Delete(path);", HandleDelete)]
    public void Every_way_a_folder_goes_is_read_as_the_way_it_is(string line, string way) =>
        WaysARemovalIsSpelledIn(line).ShouldBe([way]);

    [Theory]
    [InlineData("File.Delete(file.FullName);", FileDelete)]
    [InlineData("File.Move(unfinished.FullName, recording.FullName, overwrite: true);", FileMove)]
    [InlineData("one.Move();", "")]
    [InlineData("from.CanMoveTo(to);", "")]
    [InlineData("MoveTo(JobState.Running);", "")]
    [InlineData(".OnDelete(DeleteBehavior.Cascade);", "")]
    [InlineData("source.Switch(destination, sayingSo);", "")]
    public void A_call_that_is_not_a_folder_removal_is_read_as_what_it_is(string line, string way)
    {
        string[] expected = way.Length == 0 ? [] : [way];

        WaysARemovalIsSpelledIn(line).ShouldBe(expected);
    }

    [Fact]
    public void Nothing_in_the_audio_engine_removes_a_file_it_did_not_just_create()
    {
        string[] allowed =
        [
            "BlockSpool.cs",

            "UnfinishedRecordings.cs",
        ];

        var offenders = Sources()
            .Where(file => file.Directory?.Name == "MeetingTranscriber.Audio")
            .Where(file => File.ReadAllText(file.FullName).Contains("Delete(", StringComparison.Ordinal))
            .Select(file => file.Name)
            .Where(name => !allowed.Contains(name, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        offenders.ShouldBeEmpty(
            "These remove a file inside the audio engine. A spool may be the only copy of a "
            + "meeting that happened, so what removes one is named here with the reason.");
    }

    public void Dispose()
    {
        try
        {
            root.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static IReadOnlyList<FileInfo> Sources() => RepositoryTree.SourceUnder(Tree());

    private const string DirectoryDelete = "Directory.Delete";
    private const string DirectoryMove = "Directory.Move";
    private const string FileDelete = "File.Delete";
    private const string FileMove = "File.Move";
    private const string HandleDelete = "a handle's Delete";
    private const string HandleMoveTo = "a handle's MoveTo";

    [GeneratedRegex(@"(?<![.\w])(?<type>File|Directory)\.(?<way>Delete|Move)\(|\.(?<handle>Delete|MoveTo)\(")]
    private static partial Regex Removals();

    private static IReadOnlyList<string> WaysARemovalIsSpelledIn(string text) => Removals()
        .Matches(text)
        .Select(match => match.Groups["type"].Success
            ? $"{match.Groups["type"].Value}.{match.Groups["way"].Value}"
            : match.Groups["handle"].Value == "Delete" ? HandleDelete : HandleMoveTo)
        .Distinct(StringComparer.Ordinal)
        .ToList();

    private static IReadOnlyList<(string Path, IReadOnlyList<string> Ways)> RemovalsInSources()
    {
        var tree = Tree().FullName;

        return Sources()
            .Select(file => (
                Path: System.IO.Path.GetRelativePath(tree, file.FullName),
                Ways: WaysARemovalIsSpelledIn(File.ReadAllText(file.FullName))))
            .Where(found => found.Ways.Count > 0)
            .ToList();
    }

    private static DirectoryInfo Tree() => RepositoryTree.Src;

    private static void Corrupt(FileInfo file, long at)
    {
        using var stream = file.Open(FileMode.Open, FileAccess.ReadWrite);
        stream.Position = at;
        var was = stream.ReadByte();
        stream.Position = at;
        stream.WriteByte((byte)(was ^ 0xFF));
    }

    private static void CutOffMidBlock(FileInfo blocks)
    {
        using var stream = blocks.Open(FileMode.Open, FileAccess.Write);
        stream.SetLength(stream.Length - 16);
    }

    private DirectoryInfo Folder(string name) => new(Path.Combine(root.FullName, name));

    private FileStream Recording(AudioChannel channel) => new(
        BlockSpool.FileFor(Folder("daily"), channel).FullName,
        FileMode.Open,
        FileAccess.Write,
        FileShare.Read);

    private FileStream Reading(AudioChannel channel) => new(
        BlockSpool.FileFor(Folder("daily"), channel).FullName,
        FileMode.Open,
        FileAccess.Read,
        FileShare.Read);

    private Guid Recorded(string name, bool both, bool card = true)
    {
        var folder = Folder(name);
        folder.Create();
        var meeting = Guid.NewGuid();

        Spool(folder, AudioChannel.Loopback, StereoFloat);
        if (both)
        {
            Spool(folder, AudioChannel.Microphone, CheapMicrophone);
        }

        if (card)
        {
            SpoolManifest.Write(folder, new SpoolCard(
                meeting,
                Guid.NewGuid(),
                UtcTimestamp.Parse("2026-08-15T09:41:07.250Z"),
                SourceProfile.Multichannel,
                CaptureMode.WholeMachine,
                [
                    new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null),
                    new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.0}.jabra"),
                ]));
        }

        return meeting;
    }

    private static void SpoolThatChangedFormat(DirectoryInfo folder, AudioChannel channel) =>
        Fabricated.Spool(
            folder,
            channel,
            CheapMicrophone,
            Fabricated
                .Packets(
                    channel, CheapMicrophone, CheapMicrophone.SampleRate, 0, 0.5, Fabricated.Bursts(0.25))
                .Concat(Fabricated.TakingOver(
                    StereoFloat,
                    Fabricated.Packets(
                        channel, StereoFloat, StereoFloat.SampleRate, 0.5, 1, Fabricated.Bursts(0.25)))));

    private void Spool(DirectoryInfo folder, AudioChannel channel, StreamFormat format)
    {
        using var writer = SpoolWriter.Create(BlockSpool.FileFor(folder, channel), channel, format);
        foreach (var packet in Fabricated.Packets(
            channel, format, format.SampleRate, 0, 0.5, Fabricated.Bursts(0.25)))
        {
            writer.Write(packet);
        }
    }
}
