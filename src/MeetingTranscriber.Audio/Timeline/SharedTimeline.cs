using MeetingTranscriber.Audio.Capture;
using MeetingTranscriber.Domain.Audio;
using MeetingTranscriber.Domain.Time;

namespace MeetingTranscriber.Audio.Timeline;

// The one timeline both sources land on, rebuilt from the spools in a single pass when a meeting
// is finished: packets go in, interleaved stereo comes out with both channels describing the same
// instant at every frame (channel 0 loopback, channel 1 microphone). Each source is resampled onto
// the interchange rate at its measured clock rate, which is what removes drift between two crystals.
public sealed class SharedTimeline
{
    private const int WriteFrames = 4096;

    // Neither source goes quiet on its own (a microphone hands over room noise, a process loopback
    // hands over silence), so half a minute behind the other is a device gone. The meeting goes on
    // without it rather than holding the survivor in memory waiting.
    private static readonly long Stalls = 30L * CapturedAudio.SampleRate;

    private readonly TimelineSource[] sources;
    private readonly IAlignedAudio into;
    private readonly long[] offsets;
    private readonly bool[] gone;
    private readonly short[][] blocks;
    private readonly IReadOnlyList<(long From, long? To)> leftOut;
    private bool anchored;
    private long emitted;
    private long written;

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

    // leftOut: the paused stretches in QPC ticks; a stretch with no end runs to the end.
    public static SharedTimeline Of(
        StreamFormat loopback,
        StreamFormat microphone,
        IAlignedAudio into,
        IReadOnlyList<(long From, long? To)>? leftOut = null)
    {
        var sources = new TimelineSource[CapturedAudio.ChannelCount];
        sources[CapturedAudio.IndexOf(AudioChannel.Loopback)] = new TimelineSource(AudioChannel.Loopback, loopback);
        sources[CapturedAudio.IndexOf(AudioChannel.Microphone)] = new TimelineSource(AudioChannel.Microphone, microphone);

        return new SharedTimeline(sources, into, leftOut ?? []);
    }

    public void Take(CapturePacket packet)
    {
        var index = CapturedAudio.IndexOf(packet.Channel);
        if (gone[index])
        {
            // Only a new device (a stretch) or a fresh start after silence can come back; a late
            // packet of the stalled device would land on frames that are already the meeting.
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

    // Hands on everything left, padding the source that ran out first so both channels end together.
    public TimelineSummary Close()
    {
        foreach (var source in sources)
        {
            source.Finish();
        }

        Emit(flushing: true);

        return new TimelineSummary(Length(written), [.. sources.Select(Summarise)]);
    }

    private static Duration Length(long frames) =>
        Duration.FromMilliseconds(frames * 1000 / CapturedAudio.SampleRate);

    // Missing is everything of the recording this source produced nothing for: dropped stretches,
    // the wait before it opened, and the rest of the meeting after it went quiet.
    private SourceSummary Summarise(TimelineSource source, int index) => new(
        source.Channel,
        source.Rate,
        Length(source.Missing + offsets[index] + Math.Max(0, emitted - Covers(index))),
        Length(offsets[index]),
        source.CounterGivenUp,
        source.CounterUndecided,
        source.Stretches);

    // Writes every frame both sources cover, or at the close every frame either does. Until both
    // have spoken there is no origin to measure from, unless one is already Stalls ahead.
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

    // The origin is the earlier source's first frame, so a stream opened 40 ms after the other
    // starts 40 ms of silence in: closing that gap would shift one side of the call for good.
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

        var kept = LeaveOutPauses(frames);
        if (kept > 0)
        {
            into.Write(CapturedAudio.Interleave(
                blocks[CapturedAudio.IndexOf(AudioChannel.Loopback)].AsSpan(0, kept),
                blocks[CapturedAudio.IndexOf(AudioChannel.Microphone)].AsSpan(0, kept)));
        }

        emitted += frames;
        written += kept;
    }

    // Drops the frames inside a paused stretch from both channels alike, compacting what is kept.
    private int LeaveOutPauses(int frames)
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
