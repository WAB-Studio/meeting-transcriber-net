using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MeetingTranscriber.Audio;

public sealed class Playback : IDisposable
{
    private readonly WaveFileReader _wav;
    private readonly WasapiOut _out;
    private readonly VolumeSampleProvider _volume;

    private Playback(WaveFileReader wav, WasapiOut through, VolumeSampleProvider volume)
    {
        _wav = wav;
        _out = through;
        _volume = volume;
        _out.PlaybackStopped += (_, stopped) => WhatStoppedIt ??= stopped.Exception;
    }

    public Exception? WhatStoppedIt { get; private set; }

    public float Volume
    {
        get => _volume.Volume;
        set => _volume.Volume = Math.Clamp(value, 0f, 2f);
    }

    public Duration Length => Duration.FromTimeSpan(_wav.TotalTime);

    public Duration At => Duration.FromTimeSpan(_wav.CurrentTime);

    public bool IsPlaying => _out.PlaybackState == PlaybackState.Playing;

    public bool HasReachedTheEnd => _wav.Position >= _wav.Length;

    public static Playback Of(FileInfo recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        var wav = AudioFiles.Open(recording);

        try
        {
            var (heard, gain) = AsPlayed(wav.ToSampleProvider());
            var through = new WasapiOut();
            through.Init(heard);
            return new Playback(wav, through, gain);
        }
        catch (Exception refused)
        {
            wav.Dispose();
            throw new AudioCaptureException(
                $"This machine would not play '{recording.FullName}': {refused.Message}");
        }
    }

    public static (ISampleProvider Heard, VolumeSampleProvider Gain) AsPlayed(ISampleProvider recording)
    {
        ArgumentNullException.ThrowIfNull(recording);

        var folded = recording.WaveFormat.Channels == CapturedAudio.ChannelCount
            ? new StereoToMonoSampleProvider(recording) { LeftVolume = 1f, RightVolume = 1f }
            : recording;

        var gain = new VolumeSampleProvider(folded) { Volume = 1f };

        return (new SoftLimiter(gain), gain);
    }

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

    public static Duration Within(Duration wanted, Duration length) =>
        wanted > length ? length : wanted;

    public void Play()
    {
        if (HasReachedTheEnd)
        {
            _wav.Position = 0;
        }

        _out.Play();
    }

    public void Pause() => _out.Pause();

    public void Seek(Duration to) => _wav.CurrentTime = Within(to, Length).ToTimeSpan();

    public void Dispose()
    {
        _out.Dispose();
        _wav.Dispose();
    }
}
