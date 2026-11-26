using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Tests;

public sealed class SpoolChangesTests : IDisposable
{
    private static readonly UtcTimestamp Moved = UtcTimestamp.Parse("2026-08-15T10:14:52.125Z");

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public SpoolChangesTests() => folder.Create();

    [Fact]
    public void A_channel_moved_to_the_whole_machine_says_so_beside_the_card()
    {
        SpoolChanges.Append(folder, Moving());

        var read = SpoolChanges.Find(folder).ShouldHaveSingleItem();
        read.At.ShouldBe(Moved);
        read.Channel.ShouldBe(AudioChannel.Loopback);
        read.Heard.ShouldBe("everything this machine plays");
        read.WasHearing.ShouldBe("teams (pid 8124)");
    }

    [Fact]
    public void A_channel_zero_move_says_what_it_moved_to_as_well_as_its_name()
    {
        SpoolChanges.Append(folder, Moving());
        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(90),
            Heard = "msedge (pid 1000)",
            WasHearing = "everything this machine plays",
            Mode = CaptureMode.OneProgram,
        });

        var read = SpoolChanges.Find(folder);
        read[0].Mode.ShouldBe(CaptureMode.WholeMachine);
        read[1].Mode.ShouldBe(CaptureMode.OneProgram);
    }

    [Fact]
    public void A_channel_zero_line_with_no_mode_is_refused()
    {
        Should.Throw<AudioCaptureException>(
                () => SpoolChanges.Append(folder, Moving() with { Mode = null }))
            .Message.ShouldContain("not what it is obtained as");

        SpoolChanges.In(folder).Exists.ShouldBeFalse("nothing moved, so nothing is written down");

        File.WriteAllText(
            SpoolChanges.In(folder).FullName,
            "{\"at\":\"2026-08-15T10:14:00.000Z\",\"channel\":0,\"heard\":\"everything this "
            + "machine plays\",\"was_hearing\":\"teams (pid 8124)\"}" + Environment.NewLine);

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder))
            .Message.ShouldContain("not what it is obtained as");
    }

    [Fact]
    public void A_microphone_line_with_a_mode_is_refused()
    {
        Should.Throw<AudioCaptureException>(
                () => SpoolChanges.Append(folder, Replaced() with { Mode = CaptureMode.OneProgram }))
            .Message.ShouldContain("a microphone is neither");

        File.WriteAllText(
            SpoolChanges.In(folder).FullName,
            "{\"at\":\"2026-08-15T10:14:00.000Z\",\"channel\":1,\"heard\":\"Desk\","
            + "\"was_hearing\":\"Laptop\",\"mode\":\"whole_machine\"}" + Environment.NewLine);

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder))
            .Message.ShouldContain("a microphone is neither");
    }

    [Fact]
    public void A_channel_whose_device_changed_says_which_device_fed_the_rest_of_the_meeting()
    {
        SpoolChanges.Append(folder, Replaced());

        var read = SpoolChanges.Find(folder).ShouldHaveSingleItem();
        read.At.ShouldBe(Moved);
        read.Channel.ShouldBe(AudioChannel.Microphone);
        read.Heard.ShouldBe("Realtek Microphone Array");
        read.WasHearing.ShouldBe("Jabra Evolve 65");
        read.DeviceId.ShouldBe("{0.0.1.00000000}.{9c1a-realtek}");
    }

    [Fact]
    public void A_channel_zero_is_never_said_to_have_moved_onto_a_device()
    {
        Should.Throw<AudioCaptureException>(() => SpoolChanges.Append(
                folder, Moving() with { DeviceId = "{0.0.1.00000000}.{9c1a-realtek}" }))
            .Message.ShouldContain("no device ever feeds it");

        SpoolChanges.In(folder).Exists.ShouldBeFalse("nothing moved, so nothing is written down");

        File.WriteAllText(
            SpoolChanges.In(folder).FullName,
            "{\"at\":\"2026-08-15T10:14:00.000Z\",\"channel\":0,\"heard\":\"everything this "
            + "machine plays\",\"was_hearing\":\"teams (pid 8124)\",\"device\":\"{0.0.1.0}.x\"}"
            + Environment.NewLine);

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder))
            .Message.ShouldContain("no device ever feeds it");
    }

    [Fact]
    public void A_channel_zero_that_moved_names_no_device()
    {
        SpoolChanges.Append(folder, Moving());

        SpoolChanges.Find(folder).ShouldHaveSingleItem().DeviceId.ShouldBeNull();
    }

    [Fact]
    public void A_recording_nobody_moved_says_nothing()
    {
        SpoolChanges.Find(folder).ShouldBeEmpty();
        SpoolChanges.In(folder).Exists.ShouldBeFalse();
    }

    [Fact]
    public void What_was_already_written_down_is_never_written_over()
    {
        SpoolChanges.Append(folder, Moving());
        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(90),
            WasHearing = "msedge (pid 1000)",
        });

        var read = SpoolChanges.Find(folder);
        read.Count.ShouldBe(2);
        read[0].WasHearing.ShouldBe("teams (pid 8124)");
        read[0].At.ShouldBe(Moved);
        read[1].WasHearing.ShouldBe("msedge (pid 1000)");
        read[1].At.ShouldBe(Moved + Duration.FromSeconds(90));
    }

    [Fact]
    public void A_last_line_that_never_finished_landing_costs_only_itself()
    {
        SpoolChanges.Append(folder, Moving());
        File.AppendAllText(SpoolChanges.In(folder).FullName, "{\"at\":\"2026-08-15T10:1");

        SpoolChanges.Find(folder).ShouldHaveSingleItem()
            .WasHearing.ShouldBe("teams (pid 8124)");
    }

    [Fact]
    public void A_line_that_will_not_read_anywhere_else_is_refused()
    {
        File.WriteAllLines(
            SpoolChanges.In(folder).FullName,
            ["{\"at\":\"2026-08-15T10:1", "{\"at\":\"2026-08-15T10:14:52.125Z\",\"channel\":0}"]);

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder))
            .Message.ShouldContain(SpoolChanges.FileName);
    }

    [Fact]
    public void A_change_that_names_no_channel_is_refused()
    {
        File.WriteAllText(
            SpoolChanges.In(folder).FullName,
            "{\"at\":\"2026-08-15T10:14:52.125Z\",\"heard\":\"Speakers\",\"was_hearing\":\"teams\"}\n");

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder));
    }

    [Fact]
    public void A_change_that_does_not_say_what_the_channel_was_on_is_refused()
    {
        File.WriteAllText(
            SpoolChanges.In(folder).FullName,
            "{\"at\":\"2026-08-15T10:14:52.125Z\",\"channel\":0,"
            + "\"heard\":\"everything this machine plays\"}\n");

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder))
            .Message.ShouldContain("was_hearing");
    }

    [Fact]
    public void A_finished_line_that_will_not_read_is_refused_rather_than_taken_for_a_torn_write()
    {
        File.WriteAllText(SpoolChanges.In(folder).FullName, "{\"at\":\"2026-08-15T10:1\n");

        Should.Throw<AudioCaptureException>(() => SpoolChanges.Find(folder));
    }

    [Fact]
    public void A_folder_still_holding_a_recordings_changes_is_not_recorded_into()
    {
        SpoolChanges.Append(folder, Moving());

        Should.Throw<AudioCaptureException>(() => BlockSpool.EnsureNothingRecordedIn(folder))
            .Message.ShouldContain(SpoolChanges.FileName);
    }

    [Fact]
    public void An_append_behind_a_torn_write_does_not_glue_itself_onto_it()
    {
        SpoolChanges.Append(folder, Moving());
        File.AppendAllText(SpoolChanges.In(folder).FullName, "{\"at\":\"2026-08-15T10:1");

        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(90),
            WasHearing = "msedge (pid 1000)",
        });

        var read = SpoolChanges.Find(folder);
        read.Count.ShouldBe(2);
        read[0].WasHearing.ShouldBe("teams (pid 8124)");
        read[1].WasHearing.ShouldBe("msedge (pid 1000)");
    }

    [Fact]
    public void A_torn_write_is_dropped_even_when_all_but_its_line_break_landed()
    {
        SpoolChanges.Append(folder, Moving());
        using (var trimming = SpoolChanges.In(folder).Open(FileMode.Open, FileAccess.Write))
        {
            trimming.SetLength(trimming.Length - Environment.NewLine.Length);
        }

        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(90),
            WasHearing = "msedge (pid 1000)",
        });

        SpoolChanges.Find(folder).ShouldHaveSingleItem()
            .WasHearing.ShouldBe("msedge (pid 1000)");
    }

    [Fact]
    public void Settling_a_tail_leaves_every_line_already_written_byte_for_byte()
    {
        SpoolChanges.Append(folder, Moving());
        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(90),
            WasHearing = "msedge (pid 1000)",
        });

        var already = File.ReadAllBytes(SpoolChanges.In(folder).FullName);
        File.AppendAllText(SpoolChanges.In(folder).FullName, "{\"at\":\"2026-08-15T10:1");

        SpoolChanges.Append(folder, Moving() with
        {
            At = Moved + Duration.FromSeconds(180),
            WasHearing = "zoom (pid 4400)",
        });

        var settled = File.ReadAllBytes(SpoolChanges.In(folder).FullName);
        settled.Length.ShouldBeGreaterThan(already.Length);
        settled[..already.Length].ShouldBe(already);

        var read = SpoolChanges.Find(folder);
        read.Count.ShouldBe(3);
        read[0].WasHearing.ShouldBe("teams (pid 8124)");
        read[1].WasHearing.ShouldBe("msedge (pid 1000)");
        read[2].WasHearing.ShouldBe("zoom (pid 4400)");
    }

    [Fact]
    public void A_folder_whose_only_line_never_landed_starts_again_from_the_next_change()
    {
        File.WriteAllText(SpoolChanges.In(folder).FullName, "{\"at\":\"2026-08-15T10:1");

        SpoolChanges.Append(folder, Moving());

        SpoolChanges.Find(folder).ShouldHaveSingleItem()
            .WasHearing.ShouldBe("teams (pid 8124)");
    }

    [Fact]
    public void An_ordinary_append_adds_one_line_and_nothing_else()
    {
        SpoolChanges.Append(folder, Moving());
        SpoolChanges.Append(folder, Moving() with { At = Moved + Duration.FromSeconds(90) });

        File.ReadAllLines(SpoolChanges.In(folder).FullName).Length.ShouldBe(2);
    }

    [Fact]
    public void A_change_written_while_somebody_is_reading_the_folder_still_lands()
    {
        SpoolChanges.Append(folder, Moving());

        using (var reading = new FileStream(SpoolChanges.In(folder).FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            SpoolChanges.Append(folder, Replaced() with { At = Moved + Duration.FromSeconds(90) });
        }

        SpoolChanges.Find(folder).Select(change => change.Channel)
            .ShouldBe([AudioChannel.Loopback, AudioChannel.Microphone]);
    }

    [Fact]
    public void Two_channels_handing_over_at_once_both_land()
    {
        const int Each = 20;

        var moving = Enumerable.Range(0, Each).Select(step => Moving() with
        {
            At = Moved + Duration.FromSeconds(step),
        });

        var replaced = Enumerable.Range(0, Each).Select(step => Replaced() with
        {
            At = Moved + Duration.FromSeconds(step),
        });

        Parallel.ForEach(
            moving.Zip(replaced).SelectMany(pair => new[] { pair.First, pair.Second }),
            change => SpoolChanges.Append(folder, change));

        SpoolChanges.Find(folder).Count.ShouldBe(Each * 2);
    }

    public void Dispose()
    {
        try
        {
            folder.Delete(recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static SourceChanged Moving() => new(
        Moved,
        AudioChannel.Loopback,
        "everything this machine plays",
        "teams (pid 8124)",
        Mode: CaptureMode.WholeMachine);

    private static SourceChanged Replaced() => new(
        Moved,
        AudioChannel.Microphone,
        "Realtek Microphone Array",
        "Jabra Evolve 65",
        "{0.0.1.00000000}.{9c1a-realtek}");
}
