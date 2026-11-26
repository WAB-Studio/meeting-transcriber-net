using System.Diagnostics.CodeAnalysis;

using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Audio;

using NAudio.Dsp;

namespace MeetingTranscriber.Audio.Timeline;

// One source on its way onto the shared timeline: decoded to mono, gaps put back as silence, and
// resampled onto the interchange rate. Drift correction is the resampling ratio alone, steered on
// every feed so the source lands where the shared clock says that stretch belongs; that keeps it
// aligned at every point (a citation an hour in lands on the right words) and is inaudible.
// A source is a sequence of stretches, one per device it was handed over to, each with its own
// format, clock, counter and resampler; the gap between two is silence counted as missing.
internal sealed class TimelineSource
{
    // How far the ratio may be steered off the label. Wider than SourceClock's 0.5% tolerance on
    // purpose: the leftover half percent works off accumulated error (50 ms in 10 s) inaudibly.
    private const double Steering = 0.01;

    private const int FeedFrames = 16_384;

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

    private long stretchStart;
    private long stretchFirstPosition;

    // How much of this source's timeline the recording went on without after giving it up.
    private long writtenWithout;

    private long nextPosition;
    private bool speaking;
    private bool counterGivenUp;
    private bool counterUndecided;

    internal TimelineSource(AudioChannel channel, StreamFormat format)
    {
        Channel = channel;
        Open(format);
    }

    internal AudioChannel Channel { get; }

    internal bool Started { get; private set; }

    // Between devices, or before the first one has spoken.
    internal bool Between => !speaking;

    // When this source's very first frame was read, which is what it is placed by.
    internal MonotonicInstant Anchor { get; private set; }

    internal double Rate => clock.Rate;

    internal int Stretches { get; private set; }

    internal bool CounterGivenUp => counterGivenUp || positions.CounterGivenUp;

    internal bool CounterUndecided => counterUndecided || positions.CounterUndecided;

    internal long Produced { get; private set; }

    internal int Waiting => buffer.Count;

    internal long Missing { get; private set; }

    internal void Read(Span<short> into) => buffer.Take(into);

    internal void Finish() => Drain();

    internal void Take(CapturePacket packet)
    {
        if (packet.Opening is { } opening)
        {
            Drain();
            counterGivenUp |= positions.CounterGivenUp;
            counterUndecided |= positions.CounterUndecided;
            Open(opening);
        }

        var first = !speaking;

        // A device may disown the instant on its first blocks; a stretch is placed from the first
        // one it vouches for.
        if (first && !packet.TimingIsSound)
        {
            if (!Started)
            {
                throw new AudioCaptureException(
                    $"The {Channel} source opened with a packet whose position and instant the "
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
        else if (position > nextPosition)
        {
            // Frames the device skipped: real silence through the resampler, so the filter keeps phase.
            var before = Produced;
            FeedSilence(position - nextPosition, nextPosition);
            Missing += Produced - before;
        }

        if (frames > 0)
        {
            if (decoded.Length < frames)
            {
                decoded = new float[frames];
            }

            Samples.ToMono(packet.Samples.Span, format, decoded);
            Feed(decoded.AsSpan(0, frames), position);
        }

        nextPosition = position + frames;
    }

    [MemberNotNull(nameof(format), nameof(clock), nameof(positions), nameof(resampler))]
    private void Open(StreamFormat opening)
    {
        format = opening;
        clock = new SourceClock(Channel, opening.SampleRate);
        positions = new SourcePositions(opening.SampleRate);
        speaking = false;
        Stretches++;

        resampler = new WdlResampler();
        resampler.SetMode(interp: true, filtercnt: 2, sinc: false);
        resampler.SetFeedMode(wantInputDriven: true);
    }

    // Places a stretch's first frame: by its own instant against the source's first one, never
    // before what is already written. The seam to the previous stretch is plain zeroes at the
    // interchange rate, since nothing on either side is inside a resampler.
    private void Begin(CapturePacket packet)
    {
        if (!Started)
        {
            Started = true;
            Anchor = packet.CapturedAt;
        }

        var since = (long)Math.Round(
            packet.CapturedAt.Since(Anchor) * (double)CapturedAudio.SampleRate
            / MonotonicInstant.TicksPerSecond);

        var already = Math.Max(Produced, writtenWithout);
        stretchStart = Math.Max(already, since);

        var seam = stretchStart - Produced;
        var queued = stretchStart - already;

        Missing += seam;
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

    // Flushes what the resampler's filter still holds, at the end of a stretch.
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

    // Closed loop on the output: aims at where the shared clock says this source should have
    // reached by endPosition, minus what it has produced, so filter delay and rounding are
    // absorbed by the next feed instead of accumulating.
    private void Resample(ReadOnlySpan<float> input, long endPosition)
    {
        var target = stretchStart
            + ((endPosition - stretchFirstPosition) * CapturedAudio.SampleRate / clock.Rate);
        var wanted = target - Produced;

        var ratio = wanted > 0 ? input.Length * (double)CapturedAudio.SampleRate / wanted : double.MaxValue;
        resampler.SetRates(
            Math.Clamp(ratio, format.SampleRate * (1 - Steering), format.SampleRate * (1 + Steering)),
            CapturedAudio.SampleRate);

        for (var fed = 0; fed < input.Length;)
        {
            var room = resampler.ResamplePrepare(input.Length - fed, 1, out var into, out var offset);
            var taken = Math.Min(room, input.Length - fed);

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
