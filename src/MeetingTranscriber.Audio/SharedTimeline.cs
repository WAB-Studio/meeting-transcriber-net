using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio;

public sealed class SharedTimeline
{
    private const int WriteFrames = 4096;

    private static readonly long Stalls = 30L * CapturedAudio.SampleRate;

    private readonly TimelineSource[] sources;
    private readonly IAlignedAudio into;
    private readonly long[] offsets;
    private readonly bool[] gone;
    private readonly short[][] blocks;
    private int inside;
    private bool anchored;
    private bool closed;
    private long emitted;
    private long written;

    private readonly IReadOnlyList<(long From, long? To)> leftOut;

    private (long From, long To)[] cut = [];

    private SharedTimeline(
        TimelineSource[] sources, IAlignedAudio into, IReadOnlyList<(long From, long? To)> leftOut)
    {
        this.sources = sources;
        this.into = into;
        this.leftOut = leftOut;
        offsets = new long[sources.Length];
        gone = new bool[sources.Length];
        blocks = [.. sources.Select(_ => new short[WriteFrames])];
    }

    public static SharedTimeline Of(
        StreamFormat loopback,
        StreamFormat microphone,
        IAlignedAudio into,
        IReadOnlyList<(long From, long? To)>? leftOut = null)
    {
        ArgumentNullException.ThrowIfNull(loopback);
        ArgumentNullException.ThrowIfNull(microphone);
        ArgumentNullException.ThrowIfNull(into);

        var sources = new TimelineSource[CapturedAudio.ChannelCount];
        sources[CapturedAudio.IndexOf(AudioChannel.Loopback)] = new TimelineSource(AudioChannel.Loopback, loopback);
        sources[CapturedAudio.IndexOf(AudioChannel.Microphone)] = new TimelineSource(AudioChannel.Microphone, microphone);

        return new SharedTimeline(sources, into, leftOut ?? []);
    }

    public void Take(CapturePacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        Alone();
        try
        {
            if (closed)
            {
                throw new AudioCaptureException($"A {packet.Channel} packet arrived after the timeline was closed.");
            }

            var index = CapturedAudio.IndexOf(packet.Channel);
            if (gone[index])
            {
                if (packet.Opening is null && !sources[index].Between)
                {
                    throw new AudioCaptureException(
                        $"The {packet.Channel} source went quiet for {Stalls / CapturedAudio.SampleRate} seconds "
                        + "and the recording went on without it, so this packet has nowhere left to go.");
                }

                sources[index].GivenUpAt(Math.Max(0, emitted - offsets[index]));
                gone[index] = false;
            }

            sources[index].Take(packet);
            Emit(flushing: false);
        }
        finally
        {
            Leave();
        }
    }

    public TimelineSummary Close()
    {
        Alone();
        try
        {
            if (closed)
            {
                throw new AudioCaptureException("This timeline is already closed.");
            }

            closed = true;

            foreach (var source in sources)
            {
                source.Finish();
            }

            Emit(flushing: true);

            return new TimelineSummary(
                Length(written),
                [.. sources.Select(Summarise)]);
        }
        finally
        {
            Leave();
        }
    }

    private static Duration Length(long frames) =>
        Duration.FromMilliseconds(frames * 1000 / CapturedAudio.SampleRate);

    private void Alone()
    {
        if (Interlocked.Increment(ref inside) != 1)
        {
            Interlocked.Decrement(ref inside);
            throw new AudioCaptureException(
                "Two callers reached this timeline at once. It is rebuilt in one pass on one "
                + "thread, in the order the devices read the packets.");
        }
    }

    private void Leave() => Interlocked.Decrement(ref inside);

    private SourceSummary Summarise(TimelineSource source, int index)
    {
        var covered = source.Started ? offsets[index] + source.Produced : 0;

        return new SourceSummary(
            source.Channel,
            source.Rate,
            Length(source.Missing + offsets[index] + Math.Max(0, emitted - covered)),
            Length(offsets[index]),
            source.CounterGivenUp,
            source.CounterUndecided,
            source.Stretches);
    }

    private void Emit(bool flushing)
    {
        if (!anchored)
        {
            var ready = Array.TrueForAll(sources, source => source.Started)
                || ((flushing || Array.Exists(sources, source => source.Produced > Stalls))
                    && Array.Exists(sources, source => source.Started));

            if (!ready)
            {
                return;
            }

            Anchor();
        }

        var furthest = long.MinValue;
        for (var index = 0; index < sources.Length; index++)
        {
            furthest = Math.Max(furthest, Covers(index));
        }

        for (var index = 0; index < sources.Length; index++)
        {
            gone[index] |= furthest - Covers(index) > Stalls;
        }

        var limit = flushing ? furthest : long.MaxValue;
        if (!flushing)
        {
            for (var index = 0; index < sources.Length; index++)
            {
                if (!gone[index])
                {
                    limit = Math.Min(limit, Covers(index));
                }
            }
        }

        while (emitted < limit)
        {
            Write((int)Math.Min(WriteFrames, limit - emitted));
        }
    }

    private long Covers(int index) =>
        sources[index].Started ? offsets[index] + sources[index].Produced : 0;

    private void Anchor()
    {
        var origin = sources
            .Where(source => source.Started)
            .Min(source => source.Anchor);

        for (var index = 0; index < sources.Length; index++)
        {
            offsets[index] = sources[index].Started
                ? (long)Math.Round(
                    sources[index].Anchor.Since(origin)
                    * (double)CapturedAudio.SampleRate / MonotonicInstant.TicksPerSecond)
                : 0;
        }

        cut =
        [
            .. leftOut.Select(stretch => (
                From: Math.Max(0, FrameAt(stretch.From, origin)),
                To: stretch.To is { } to ? Math.Max(0, FrameAt(to, origin)) : long.MaxValue)),
        ];

        anchored = true;
    }

    private static long FrameAt(long ticks, MonotonicInstant origin) =>
        (long)Math.Ceiling(
            (ticks - origin.Ticks) * (double)CapturedAudio.SampleRate / MonotonicInstant.TicksPerSecond);

    private void Write(int frames)
    {
        for (var index = 0; index < sources.Length; index++)
        {
            var block = blocks[index].AsSpan(0, frames);

            var lead = (int)Math.Clamp(offsets[index] - emitted, 0, frames);
            var body = Math.Min(frames - lead, sources[index].Waiting);

            block[..lead].Clear();
            if (body > 0)
            {
                sources[index].Read(block.Slice(lead, body));
            }

            block[(lead + body)..].Clear();
        }

        var kept = LeaveOut(frames);
        if (kept > 0)
        {
            into.Write(CapturedAudio.Interleave(
                blocks[CapturedAudio.IndexOf(AudioChannel.Loopback)].AsSpan(0, kept),
                blocks[CapturedAudio.IndexOf(AudioChannel.Microphone)].AsSpan(0, kept)));
        }

        emitted += frames;
        written += kept;
    }

    private int LeaveOut(int frames)
    {
        if (cut.Length == 0)
        {
            return frames;
        }

        var kept = 0;
        for (var frame = 0; frame < frames;)
        {
            var at = emitted + frame;
            var inside = Array.Find(cut, stretch => at >= stretch.From && at < stretch.To);
            if (inside != default)
            {
                frame += (int)Math.Min(frames - frame, inside.To - at);
                continue;
            }

            var next = cut.Where(stretch => stretch.From > at).Select(stretch => stretch.From).DefaultIfEmpty(long.MaxValue).Min();
            var run = (int)Math.Min(frames - frame, next - at);

            foreach (var block in blocks)
            {
                block.AsSpan(frame, run).CopyTo(block.AsSpan(kept));
            }

            kept += run;
            frame += run;
        }

        return kept;
    }
}
