using System.Diagnostics.CodeAnalysis;

using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

using NAudio.Dsp;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

internal sealed class TimelineSource
{
    private const double Steering = 0.01;

    private const int FeedFrames = 16_384;

    private readonly AudioChannel channel;
    private readonly SampleBuffer buffer = new();

    private StreamFormat format;
    private SourceClock clock;
    private SourcePositions positions;
    private WdlResampler resampler;

    private float[] decoded = [];
    private float[] resampled = [];
    private short[] written = [];
    private float[] silence = [];
    private short[] quiet = [];

    private MonotonicInstant origin;

    private long stretchStart;

    private long stretchFirstPosition;

    private long writtenWithout;

    private long nextPosition;
    private long missing;
    private int stretches;
    private bool started;
    private bool speaking;
    private bool counterGivenUp;
    private bool counterUndecided;

    internal TimelineSource(AudioChannel channel, StreamFormat format)
    {
        this.channel = channel;
        Open(format);
    }

    internal AudioChannel Channel => channel;

    internal bool Started => started;

    internal bool Between => !speaking;

    internal MonotonicInstant Anchor => origin;

    internal double Rate => clock.Rate;

    internal int Stretches => stretches;

    internal bool CounterGivenUp => counterGivenUp || positions.CounterGivenUp;

    internal bool CounterUndecided => counterUndecided || positions.CounterUndecided;

    internal long Produced { get; private set; }

    internal int Waiting => buffer.Count;

    internal void Read(Span<short> into) => buffer.Take(into);

    internal long Missing => missing;

    internal void Finish() => Drain();

    internal void Take(CapturePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        if (packet.Opening is { } opening)
        {
            Drain();
            counterGivenUp |= positions.CounterGivenUp;
            counterUndecided |= positions.CounterUndecided;
            Open(opening);
        }

        var first = !speaking;

        if (first && !packet.TimingIsSound)
        {
            if (!started)
            {
                throw new AudioCaptureException(
                    $"The {channel} source opened with a packet whose position and instant the "
                    + "device would not vouch for, and there is nothing to measure the rest of it "
                    + "against.");
            }

            return;
        }

        var frames = Samples.FramesIn(packet.Samples.Length, format);

        var position = positions.For(packet, frames);

        if (packet.TimingIsSound)
        {
            clock.Observe(position, packet.CapturedAt);
        }

        if (first)
        {
            speaking = true;
            stretchFirstPosition = position;
            Begin(packet);
            nextPosition = position;
        }
        else if (position < nextPosition)
        {
            throw new AudioCaptureException(
                $"The {channel} source was placed at frame {position} after reaching {nextPosition}, "
                + "which is a fault in this build rather than anything the device did.");
        }
        else if (position > nextPosition)
        {
            var before = Produced;
            FeedSilence(position - nextPosition, nextPosition);
            missing += Produced - before;
        }

        if (frames > 0)
        {
            EnsureDecoded(frames);
            Samples.ToMono(packet.Samples.Span, format, decoded);
            Feed(decoded.AsSpan(0, frames), position);
        }

        nextPosition = position + frames;
    }

    [MemberNotNull(nameof(format), nameof(clock), nameof(positions), nameof(resampler))]
    private void Open(StreamFormat opening)
    {
        ArgumentNullException.ThrowIfNull(opening);

        Samples.ReaderFor(opening);

        format = opening;
        clock = new SourceClock(channel, opening.SampleRate);
        positions = new SourcePositions(opening.SampleRate);
        speaking = false;
        stretches++;

        resampler = new WdlResampler();

        resampler.SetMode(interp: true, filtercnt: 2, sinc: false);
        resampler.SetFeedMode(wantInputDriven: true);
    }

    private void Begin(CapturePacket packet)
    {
        if (!started)
        {
            started = true;
            origin = packet.CapturedAt;
        }

        var since = (long)Math.Round(
            packet.CapturedAt.Since(origin) * (double)CapturedAudio.SampleRate
            / MonotonicInstant.TicksPerSecond);

        var already = Math.Max(Produced, writtenWithout);
        stretchStart = Math.Max(already, since);

        var seam = stretchStart - Produced;
        var queued = stretchStart - already;

        missing += seam;
        Produced += seam - queued;
        Quiet(queued);
    }

    internal void GivenUpAt(long frames) => writtenWithout = Math.Max(writtenWithout, frames);

    private void Quiet(long frames)
    {
        if (frames <= 0)
        {
            return;
        }

        if (quiet.Length < FeedFrames)
        {
            quiet = new short[FeedFrames];
        }

        for (long done = 0; done < frames;)
        {
            var take = (int)Math.Min(quiet.Length, frames - done);
            buffer.Add(quiet.AsSpan(0, take));
            done += take;
        }

        Produced += frames;
    }

    private void Drain()
    {
        if (!speaking)
        {
            return;
        }

        resampler.ResamplePrepare(1, 1, out _, out _);
        EnsureResampled(FeedFrames);
        Keep(resampler.ResampleOut(resampled, 0, 0, resampled.Length, 1));
    }

    private void FeedSilence(long frames, long from)
    {
        if (silence.Length < FeedFrames)
        {
            silence = new float[FeedFrames];
        }

        for (long done = 0; done < frames;)
        {
            var take = (int)Math.Min(FeedFrames, frames - done);
            Resample(silence.AsSpan(0, take), from + done + take);
            done += take;
        }
    }

    private void Feed(ReadOnlySpan<float> input, long from)
    {
        for (var done = 0; done < input.Length;)
        {
            var take = Math.Min(FeedFrames, input.Length - done);
            Resample(input.Slice(done, take), from + done + take);
            done += take;
        }
    }

    private void Resample(ReadOnlySpan<float> input, long endPosition)
    {
        var rate = clock.Rate;
        var target = stretchStart
            + ((endPosition - stretchFirstPosition) * CapturedAudio.SampleRate / rate);
        var wanted = target - Produced;

        var ratio = wanted > 0 ? input.Length * (double)CapturedAudio.SampleRate / wanted : double.MaxValue;
        resampler.SetRates(
            Math.Clamp(ratio, format.SampleRate * (1 - Steering), format.SampleRate * (1 + Steering)),
            CapturedAudio.SampleRate);

        for (var fed = 0; fed < input.Length;)
        {
            var room = resampler.ResamplePrepare(input.Length - fed, 1, out var into, out var offset);
            var taken = Math.Min(room, input.Length - fed);
            if (taken <= 0)
            {
                throw new AudioCaptureException($"The {channel} resampler stopped taking samples.");
            }

            input.Slice(fed, taken).CopyTo(into.AsSpan(offset, taken));
            fed += taken;

            EnsureResampled(taken);
            Keep(resampler.ResampleOut(resampled, 0, taken, resampled.Length, 1));
        }
    }

    private void Keep(int made)
    {
        if (made <= 0)
        {
            return;
        }

        Samples.ToPcm16(resampled.AsSpan(0, made), written);
        buffer.Add(written.AsSpan(0, made));
        Produced += made;
    }

    private void EnsureDecoded(int frames)
    {
        if (decoded.Length < frames)
        {
            decoded = new float[frames];
        }
    }

    private void EnsureResampled(int input)
    {
        var room = (int)Math.Ceiling(input * CapturedAudio.SampleRate / (format.SampleRate * (1 - Steering))) + 256;
        if (resampled.Length < room)
        {
            resampled = new float[room];
            written = new short[room];
        }
    }
}
