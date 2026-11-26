using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Tests;

public sealed class SpoolManifestTests : IDisposable
{
    private static readonly UtcTimestamp Started = UtcTimestamp.Parse("2026-08-15T09:41:07.250Z");

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public SpoolManifestTests() => folder.Create();

    [Fact]
    public void A_recording_says_which_meeting_it_is_when_it_started_and_under_what_profile()
    {
        var written = Card();

        SpoolManifest.Write(folder, written);

        var read = SpoolManifest.Find(folder).ShouldNotBeNull();
        read.MeetingId.ShouldBe(written.MeetingId);
        read.CaptureRunId.ShouldBe(written.CaptureRunId);
        read.StartedAt.ShouldBe(Started);
        read.Profile.ShouldBe(SourceProfile.Multichannel);
    }

    [Fact]
    public void A_recording_says_what_fed_each_of_its_channels()
    {
        SpoolManifest.Write(folder, Card());

        var read = SpoolManifest.Find(folder).ShouldNotBeNull();

        read.Sources.Select(source => source.Channel)
            .ShouldBe([AudioChannel.Loopback, AudioChannel.Microphone]);
        read.On(AudioChannel.Loopback).Heard.ShouldBe("everything this machine plays");
        read.On(AudioChannel.Loopback).DeviceId.ShouldBeNull();
        read.On(AudioChannel.Microphone).Heard.ShouldBe("Jabra Evolve 65");
        read.On(AudioChannel.Microphone).DeviceId.ShouldBe("{0.0.1.00000000}.jabra");
        read.Mode.ShouldBe(CaptureMode.WholeMachine);
    }

    [Theory]
    [InlineData(CaptureMode.OneProgram, "teams (pid 8124)")]
    [InlineData(CaptureMode.WholeMachine, "everything this machine plays")]
    public void Which_of_the_two_channel_zero_opened_as_is_the_cards_own_field(
        CaptureMode mode, string heard)
    {
        SpoolManifest.Write(folder, Card() with
        {
            Mode = mode,
            Sources =
            [
                new SpooledSource(AudioChannel.Loopback, heard, null),
                new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.00000000}.jabra"),
            ],
        });

        var read = SpoolManifest.Find(folder).ShouldNotBeNull();

        read.Mode.ShouldBe(mode);
        read.On(AudioChannel.Loopback).Heard.ShouldBe(heard);
        read.On(AudioChannel.Loopback).DeviceId.ShouldBeNull();
    }

    [Fact]
    public void What_a_recording_says_about_itself_is_written_once()
    {
        var first = Card();
        SpoolManifest.Write(folder, first);

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Write(folder, Card()))
            .Message.ShouldContain("written once");

        SpoolManifest.Find(folder).ShouldNotBeNull().MeetingId.ShouldBe(first.MeetingId);
    }

    [Fact]
    public void A_folder_that_already_says_what_it_holds_takes_no_recording()
    {
        SpoolManifest.Write(folder, Card());

        Should.Throw<AudioCaptureException>(() => BlockSpool.EnsureNothingRecordedIn(folder))
            .Message.ShouldContain(SpoolManifest.FileName);
    }

    [Fact]
    public void A_recording_whose_card_never_landed_reads_as_one_without_a_card()
    {
        SpoolManifest.Find(folder).ShouldBeNull();
    }

    [Fact]
    public void A_card_that_does_not_read_as_json_is_refused_naming_the_file()
    {
        File.WriteAllText(SpoolManifest.In(folder).FullName, "{ this is not");

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Find(folder))
            .Message.ShouldContain(SpoolManifest.FileName);
    }

    [Theory]
    [InlineData("\"meeting\"", "meeting")]
    [InlineData("\"capture_run\"", "capture_run")]
    [InlineData("\"started_at\"", "started_at")]
    [InlineData("\"source_profile\"", "source_profile")]
    [InlineData("\"others_capture_mode\"", "others_capture_mode")]
    public void A_card_missing_something_that_identifies_the_recording_is_refused(string key, string says)
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(card.FullName, File.ReadAllText(card.FullName).Replace(key, "\"was\"", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card)).Message.ShouldContain(says);
    }

    [Fact]
    public void A_card_naming_one_of_its_channels_twice_is_refused()
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(
            card.FullName,
            File.ReadAllText(card.FullName).Replace("\"channel\": 1", "\"channel\": 0", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card))
            .Message.ShouldContain("twice");
    }

    [Fact]
    public void A_card_saying_a_device_fed_channel_zero_is_refused()
    {
        SpoolManifest.Write(folder, Card() with
        {
            Sources =
            [
                new SpooledSource(
                    AudioChannel.Loopback, "Speakers (Realtek)", "{0.0.0.00000000}.speakers"),
                new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.00000000}.jabra"),
            ],
        });

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Find(folder))
            .Message.ShouldContain("{0.0.0.00000000}.speakers");
    }

    [Fact]
    public void A_card_whose_source_names_no_channel_is_refused_rather_than_read_as_channel_0()
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(
            card.FullName,
            File.ReadAllText(card.FullName).Replace("\"channel\": 1", "\"was\": 1", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card))
            .Message.ShouldContain("channel");
    }

    [Fact]
    public void A_card_naming_fewer_channels_than_its_profile_promises_is_refused()
    {
        SpoolManifest.Write(folder, Card() with
        {
            Sources = [new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null)],
        });

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Find(folder))
            .Message.ShouldContain("sources");
    }

    [Fact]
    public void A_card_naming_no_source_at_all_is_refused()
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(
            card.FullName,
            File.ReadAllText(card.FullName).Replace("\"sources\"", "\"was\"", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card))
            .Message.ShouldContain("sources");
    }

    [Fact]
    public void A_card_naming_a_capture_mode_this_build_does_not_have_is_refused()
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(
            card.FullName,
            File.ReadAllText(card.FullName).Replace("whole_machine", "WholeMachine", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card))
            .Message.ShouldContain("others_capture_mode");
    }

    [Fact]
    public void A_card_naming_a_channel_this_build_does_not_have_is_refused()
    {
        SpoolManifest.Write(folder, Card());
        var card = SpoolManifest.In(folder);
        File.WriteAllText(
            card.FullName,
            File.ReadAllText(card.FullName).Replace("\"channel\": 1", "\"channel\": 7", StringComparison.Ordinal));

        Should.Throw<AudioCaptureException>(() => SpoolManifest.Read(card)).Message.ShouldContain("channel");
    }

    [Fact]
    public void A_card_is_readable_by_a_person_holding_nothing_but_the_folder()
    {
        SpoolManifest.Write(folder, Card());

        var written = File.ReadAllText(SpoolManifest.In(folder).FullName);

        written.ShouldContain("\"meeting\"");
        written.ShouldContain("\"capture_run\"");
        written.ShouldContain("\"started_at\": \"2026-08-15T09:41:07.250Z\"");
        written.ShouldContain("\"source_profile\": \"multichannel\"");
        written.ShouldContain("\"others_capture_mode\": \"whole_machine\"");
        written.ShouldContain("\"channel\": 0");
        written.ShouldContain(Environment.NewLine);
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

    private static SpoolCard Card() => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        Started,
        SourceProfile.Multichannel,
        CaptureMode.WholeMachine,
        [
            new SpooledSource(AudioChannel.Loopback, "everything this machine plays", null),
            new SpooledSource(AudioChannel.Microphone, "Jabra Evolve 65", "{0.0.1.00000000}.jabra"),
        ]);
}
