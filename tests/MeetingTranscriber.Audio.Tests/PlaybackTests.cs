using MeetingTranscriber.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingTranscriber.Audio.Tests;

public class PlaybackTests
{
    private static readonly Duration Meeting = Duration.FromMilliseconds(1_360_000);

    [Fact]
    public void A_seek_inside_the_recording_lands_where_it_was_asked_for()
    {
        var wanted = Duration.FromMilliseconds(287_000);

        Playback.Within(wanted, Meeting).ShouldBe(wanted);
    }

    [Fact]
    public void Dragging_to_the_very_end_means_the_end_rather_than_a_refusal()
    {
        Playback.Within(Meeting + Duration.FromMilliseconds(1), Meeting).ShouldBe(Meeting);
        Playback.Within(Duration.FromMilliseconds(long.MaxValue / 2), Meeting).ShouldBe(Meeting);
    }

    [Fact]
    public void There_is_no_seek_before_the_start_to_be_had()
    {
        Should.Throw<ArgumentOutOfRangeException>(
            () => Duration.Zero - Duration.FromMilliseconds(5_000));
    }

    [Fact]
    public void The_two_ends_of_a_recording_are_themselves_reachable()
    {
        Playback.Within(Duration.Zero, Meeting).ShouldBe(Duration.Zero);
        Playback.Within(Meeting, Meeting).ShouldBe(Meeting);
    }

    [Fact]
    public void A_recording_that_is_not_there_is_refused_naming_the_file()
    {
        var missing = new FileInfo(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():n}.wav"));

        Should.Throw<AudioCaptureException>(() => Playback.Of(missing))
            .Message.ShouldContain(missing.FullName);
    }

    [Fact]
    public void A_file_that_is_not_a_wav_is_refused_naming_the_file_and_not_the_machine()
    {
        var notAWav = new FileInfo(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():n}.wav"));
        File.WriteAllText(notAWav.FullName, "this is not a RIFF header");

        try
        {
            Should.Throw<AudioCaptureException>(() => Playback.Of(notAWav))
                .Message.ShouldContain(notAWav.FullName);
        }
        finally
        {
            notAWav.Delete();
        }
    }

    [Fact]
    public void One_side_speaking_is_heard_at_its_own_level_and_both_never_pass_full_scale()
    {
        var (folded, _) = Playback.AsPlayed(
            new Fabricated(channels: 2, [0.4f, 0f, 0f, 0.4f, 1f, 1f, -1f, -1f]));

        folded.WaveFormat.Channels.ShouldBe(1);

        var heard = new float[4];
        folded.Read(heard, 0, heard.Length).ShouldBe(4);

        heard[0].ShouldBe(0.4f, 1e-6f);
        heard[1].ShouldBe(0.4f, 1e-6f);
        heard[2].ShouldBeLessThan(1f);
        heard[2].ShouldBeGreaterThan(0.9f);
        heard[3].ShouldBeGreaterThan(-1f);
        heard[3].ShouldBeLessThan(-0.9f);
    }

    [Fact]
    public void The_volume_scales_what_is_heard()
    {
        var (heard, gain) = Playback.AsPlayed(new Fabricated(channels: 2, [0.4f, 0f]));
        gain.Volume = 0.5f;

        var read = new float[1];
        heard.Read(read, 0, 1).ShouldBe(1);

        read[0].ShouldBe(0.2f, 1e-6f);
    }

    [Fact]
    public void One_track_is_not_folded_and_still_passes_the_gain_and_the_limiter()
    {
        var (heard, _) = Playback.AsPlayed(new Fabricated(channels: 1, [0.25f, 0.9f]));

        heard.WaveFormat.Channels.ShouldBe(1);

        var read = new float[2];
        heard.Read(read, 0, 2).ShouldBe(2);

        read[0].ShouldBe(0.25f, 1e-6f);
        read[1].ShouldBeLessThan(0.9f);
        read[1].ShouldBeGreaterThan(0.5f);
    }

    [Fact]
    public void Twice_the_volume_is_louder_and_still_never_passes_full_scale()
    {
        var tone = new float[64];
        for (var i = 0; i < tone.Length; i++)
        {
            tone[i] = 0.251f * MathF.Sin(i * MathF.Tau / 16f);
        }

        static float Loudest(float[] samples, float volume)
        {
            var (heard, gain) = Playback.AsPlayed(new Fabricated(channels: 1, samples));
            gain.Volume = volume;

            var read = new float[samples.Length];
            heard.Read(read, 0, read.Length).ShouldBe(read.Length);

            return read.Max(MathF.Abs);
        }

        float[] hot = [.. tone, 0.9f, -0.9f];

        Loudest(tone, 2f).ShouldBeGreaterThan(Loudest(tone, 1f));
        Loudest(hot, 2f).ShouldBeLessThan(1f);
    }

    private sealed class Fabricated(int channels, float[] samples) : ISampleProvider
    {
        private int _read;

        public WaveFormat WaveFormat { get; } =
            WaveFormat.CreateIeeeFloatWaveFormat(16_000, channels);

        public int Read(float[] buffer, int offset, int count)
        {
            var giving = Math.Min(count, samples.Length - _read);
            Array.Copy(samples, _read, buffer, offset, giving);
            _read += giving;

            return giving;
        }
    }
}
