using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Testing;

using NAudio.Wave;

namespace MeetingTranscriber.Audio.Tests;

public sealed class AudioFilesTests : IDisposable
{
    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public AudioFilesTests() => folder.Create();

    [Fact]
    public void A_single_track_says_what_it_is()
    {
        var file = Steady("phone.wav", 44_100, frames: 44_100, 0.5f);

        AudioFiles.FormatOf(file).ShouldBe(new StreamFormat(44_100, 1, 16, SampleEncoding.Pcm));

        var read = AudioFiles.Read(file);
        read.Frames.ShouldBe(44_100);
        read.Length.Milliseconds.ShouldBe(1_000);
        (read.Format.Channels == AudioFiles.OneTrack).ShouldBeTrue();
    }

    [Fact]
    public void A_pair_of_channels_says_what_it_is()
    {
        var file = Steady("call.wav", 48_000, frames: 24_000, 0.5f, 0.25f);

        var read = AudioFiles.Read(file);

        read.Format.ShouldBe(new StreamFormat(48_000, 2, 16, SampleEncoding.Pcm));
        (read.Format.Channels == AudioFiles.OneTrack).ShouldBeFalse();
        read.Frames.ShouldBe(24_000);
        read.Length.Milliseconds.ShouldBe(500);
    }

    [Fact]
    public void How_long_a_file_is_is_counted_and_never_believed()
    {
        var file = ForeignWav.Truncated(
            At("cut-off.wav"), rate: 16_000, channels: 1, declared: 32_000, present: 400);

        var read = AudioFiles.Read(file);

        read.Frames.ShouldBe(200);
        read.Length.Milliseconds.ShouldBe(13);
    }

    [Fact]
    public void A_file_that_ends_inside_a_frame_costs_that_frame_and_nothing_else()
    {
        var file = ForeignWav.Truncated(
            At("cut-off.wav"), rate: 16_000, channels: 2, declared: 16_000, present: 402);
        var into = At("one-track.wav");

        AudioFiles.Read(file).Frames.ShouldBe(100);
        AudioFiles.MixDownToOneTrack(file, into).Frames.ShouldBe(100);
        AudioFiles.Read(into).Frames.ShouldBe(100);
    }

    [Fact]
    public void A_chunk_length_that_is_not_whole_frames_is_read_to_its_last_whole_one()
    {
        var file = ForeignWav.Truncated(
            At("odd.wav"), rate: 16_000, channels: 2, declared: 401, present: 401);

        AudioFiles.Read(file).Frames.ShouldBe(100);
        AudioFiles.MixDownToOneTrack(file, At("one-track.wav")).Frames.ShouldBe(100);
    }

    [Theory]
    [InlineData(0.5f, 0.25f, 0.375f)]
    [InlineData(0f, 0.8f, 0.4f)]
    [InlineData(0.8f, 0f, 0.4f)]
    public void Two_channels_become_one_by_averaging_them(float left, float right, float expected)
    {
        var file = Steady("call.wav", 32_000, frames: 1_600, left, right);
        var into = At("one-track.wav");

        var mixed = AudioFiles.MixDownToOneTrack(file, into);

        mixed.Format.ShouldBe(new StreamFormat(32_000, 1, 16, SampleEncoding.Pcm));
        mixed.Frames.ShouldBe(1_600);
        mixed.Length.Milliseconds.ShouldBe(50);

        AudioFiles.Read(into).ShouldBe(mixed);
        TrackOf(into).ShouldAllBe(sample => Math.Abs(sample - expected) < 0.001f);
    }

    [Fact]
    public void More_than_two_channels_average_the_same_way()
    {
        var file = Steady("room.wav", 16_000, frames: 800, 0.6f, 0f, 0.6f, 0f, 0.6f, 0f);
        var into = At("one-track.wav");

        var mixed = AudioFiles.MixDownToOneTrack(file, into);

        mixed.Format.ShouldBe(new StreamFormat(16_000, 1, 16, SampleEncoding.Pcm));
        mixed.Frames.ShouldBe(800);
        TrackOf(into).ShouldAllBe(sample => Math.Abs(sample - 0.3f) < 0.001f);
    }

    [Fact]
    public void One_track_mixed_down_is_the_same_track()
    {
        var file = Steady("phone.wav", 16_000, frames: 800, 0.5f);

        AudioFiles.MixDownToOneTrack(file, At("one-track.wav"))
            .Format.ShouldBe(new StreamFormat(16_000, 1, 16, SampleEncoding.Pcm));
        TrackOf(At("one-track.wav")).ShouldAllBe(sample => Math.Abs(sample - 0.5f) < 0.001f);
    }

    [Theory]
    [InlineData(16_000, 2, true)]
    [InlineData(16_000, 1, false)]
    [InlineData(48_000, 2, false)]
    [InlineData(44_100, 2, false)]
    public void Only_this_applications_own_shape_reads_as_its_own(int rate, int channels, bool ours)
    {
        var levels = Enumerable.Repeat(0.4f, channels).ToArray();
        var file = Steady("maybe-ours.wav", rate, frames: 160, levels);

        (AudioFiles.FormatOf(file) == MeetingAudio.Interchange).ShouldBe(ours);
    }

    [Theory]
    [InlineData("meeting.m4a", new byte[] { 0x00, 0x00, 0x00, 0x20, 0x66, 0x74, 0x79, 0x70 })]
    [InlineData("empty.wav", new byte[0])]
    [InlineData("half-a-header.wav", new byte[] { 0x52, 0x49, 0x46, 0x46 })]
    public void What_is_not_a_wav_is_refused_saying_so(string name, byte[] contents)
    {
        var file = At(name);
        File.WriteAllBytes(file.FullName, contents);

        var refused = Should.Throw<AudioCaptureException>(() => AudioFiles.FormatOf(file));

        refused.Message.ShouldContain(name);
        refused.Message.ShouldContain("WAV");
    }

    [Fact]
    public void Audio_that_is_not_there_is_refused_saying_where_it_was_looked_for()
    {
        Should.Throw<AudioCaptureException>(() => AudioFiles.FormatOf(At("gone.wav")))
            .Message.ShouldContain("gone.wav");
    }

    [Fact]
    public void A_file_that_runs_at_no_rate_is_refused()
    {
        var file = ForeignWav.AtNoRate(At("stopped-clock.wav"), channels: 1, bytes: 400);

        Should.Throw<AudioCaptureException>(() => AudioFiles.Read(file))
            .Message.ShouldContain("no rate");
    }

    [Fact]
    public void A_width_this_build_cannot_read_stops_at_the_mix_down()
    {
        var file = ForeignWav.Wide(At("studio.wav"), rate: 48_000, channels: 2, frames: 100);
        var into = At("one-track.wav");

        AudioFiles.FormatOf(file).BitsPerSample.ShouldBe(24);

        Should.Throw<AudioCaptureException>(() => AudioFiles.MixDownToOneTrack(file, into))
            .Message.ShouldContain("24 bit");

        into.Refresh();
        into.Exists.ShouldBeFalse();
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

    private FileInfo At(string name) => new(Path.Combine(folder.FullName, name));

    private FileInfo Steady(string name, int rate, int frames, params float[] levels) =>
        ForeignWav.Steady(At(name), rate, frames, levels);

    private static float[] TrackOf(FileInfo wav)
    {
        using var reader = new WaveFileReader(wav.FullName);
        var format = StreamFormat.Of(reader.WaveFormat);
        format.Channels.ShouldBe(AudioFiles.OneTrack);

        var bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);

        var mono = new float[bytes.Length / format.BytesPerSample];
        Samples.ToMono(bytes, format, mono);
        return mono;
    }
}
