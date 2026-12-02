using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingTranscriber.Audio.Playback;

// Plays a meeting through the default output. Both channels are summed to mono, so the two sides
// of the call are heard together, and a soft limiter keeps the sum and any boost from clipping.
public sealed class AudioPlayer : IDisposable
{
    private readonly WaveFileReader wav;
    private readonly WasapiOut output;
    private readonly VolumeSampleProvider volume;

    private AudioPlayer(WaveFileReader wav, WasapiOut output, VolumeSampleProvider volume)
    {
        this.wav = wav;
        this.output = output;
        this.volume = volume;
        output.PlaybackStopped += (_, stopped) => WhatStoppedIt ??= stopped.Exception;
    }

    public Exception? WhatStoppedIt { get; private set; }

    public float Volume
    {
        get => volume.Volume;
        set => volume.Volume = Math.Clamp(value, 0f, 2f);
    }

    public Duration Length => Duration.FromTimeSpan(wav.TotalTime);

    public Duration At => Duration.FromTimeSpan(wav.CurrentTime);

    public bool IsPlaying => output.PlaybackState == PlaybackState.Playing;

    public static AudioPlayer Of(FileInfo recording)
    {
        var wav = AudioFiles.Open(recording);

        try
        {
            ISampleProvider samples = wav.ToSampleProvider();
            if (samples.WaveFormat.Channels == CapturedAudio.ChannelCount)
            {
                samples = new StereoToMonoSampleProvider(samples) { LeftVolume = 1f, RightVolume = 1f };
            }

            var gain = new VolumeSampleProvider(samples) { Volume = 1f };
            var output = new WasapiOut();
            output.Init(new SoftLimiter(gain));
            return new AudioPlayer(wav, output, gain);
        }
        catch (Exception refused)
        {
            wav.Dispose();
            throw new AudioCaptureException(
                $"This machine would not play '{recording.FullName}': {refused.Message}");
        }
    }

    public void Play()
    {
        if (wav.Position >= wav.Length)
        {
            wav.Position = 0;
        }

        output.Play();
    }

    public void Pause() => output.Pause();

    public void Seek(Duration to) => wav.CurrentTime = (to > Length ? Length : to).ToTimeSpan();

    public void Dispose()
    {
        output.Dispose();
        wav.Dispose();
    }

    // Linear up to the knee, then a tanh curve that approaches full scale and never passes it.
    private sealed class SoftLimiter(ISampleProvider source) : ISampleProvider
    {
        private const float Knee = 0.5f;

        public WaveFormat WaveFormat => source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            var read = source.Read(buffer, offset, count);

            for (var i = offset; i < offset + read; i++)
            {
                var x = buffer[i];
                var over = MathF.Abs(x) - Knee;

                if (over > 0)
                {
                    buffer[i] = MathF.CopySign(Knee + ((1f - Knee) * MathF.Tanh(over / (1f - Knee))), x);
                }
            }

            return read;
        }
    }
}
