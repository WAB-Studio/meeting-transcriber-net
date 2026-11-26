using MeetingTranscriber.Audio.Spool;
using MeetingTranscriber.Audio.Files;
using MeetingTranscriber.Domain.Audio;

using NAudio.Wave;
using MeetingTranscriber.Audio.Capture;

namespace MeetingTranscriber.Audio.Tests;

public sealed class SpoolStretchTests : IDisposable
{
    private static readonly StreamFormat MonoFloat = new(48_000, 1, 32, SampleEncoding.IeeeFloat);
    private static readonly StreamFormat CheapMicrophone = new(44_100, 1, 16, SampleEncoding.Pcm);

    private readonly DirectoryInfo folder = new(Path.Combine(
        Path.GetTempPath(), "meeting-transcriber-tests", Guid.NewGuid().ToString("n")));

    public SpoolStretchTests() => folder.Create();

    [Fact]
    public void A_spool_says_where_one_device_ended_and_the_next_one_began()
    {
        var first = Packets(MonoFloat, 0, 1);
        var second = Fabricated.TakingOver(CheapMicrophone, Packets(CheapMicrophone, 2, 3)).ToList();

        Write(first.Concat(second));

        using var reader = SpoolReader.Open(File);
        var read = reader.Packets().ToList();

        reader.Format.ShouldBe(MonoFloat, "the header is still what the first block is read at");
        reader.Discarded.ShouldBe(0);
        read.Count.ShouldBe(first.Count + second.Count);

        read.Take(first.Count).ShouldAllBe(packet => packet.Opening == null);
        read[first.Count].Opening.ShouldBe(CheapMicrophone);
        read.Skip(first.Count + 1).ShouldAllBe(packet => packet.Opening == null);

        for (var index = 0; index < second.Count; index++)
        {
            read[first.Count + index].Samples.ToArray().ShouldBe(second[index].Samples.ToArray());
            read[first.Count + index].DevicePosition.ShouldBe(second[index].DevicePosition);
        }
    }

    [Fact]
    public void A_spool_cut_off_inside_the_record_that_says_a_device_took_over_keeps_what_came_first()
    {
        var first = Packets(MonoFloat, 0, 1);
        var second = Fabricated.TakingOver(CheapMicrophone, Packets(CheapMicrophone, 2, 3)).ToList();

        Write(first.Concat(second));

        Truncate(BlockSpool.HeaderBytes
            + first.Sum(packet => (long)(BlockSpool.BlockHeaderBytes + packet.Samples.Length + BlockSpool.ChecksumBytes))
            + (BlockSpool.StretchBytes / 2));

        using var reader = SpoolReader.Open(File);
        var read = reader.Packets().ToList();

        read.Count.ShouldBe(first.Count);
        reader.Discarded.ShouldBe(BlockSpool.StretchBytes / 2);
    }

    [Fact]
    public void A_record_that_does_not_hash_to_what_was_written_ends_the_file()
    {
        var first = Packets(MonoFloat, 0, 1);

        Write(first.Concat(Fabricated.TakingOver(CheapMicrophone, Packets(CheapMicrophone, 2, 3))));

        Corrupt(BlockSpool.HeaderBytes
            + first.Sum(packet => (long)(BlockSpool.BlockHeaderBytes + packet.Samples.Length + BlockSpool.ChecksumBytes))
            + BlockSpool.MagicBytes);

        using var reader = SpoolReader.Open(File);

        reader.Packets().Count().ShouldBe(first.Count);
    }

    [Fact]
    public void A_record_naming_a_format_this_build_cannot_read_is_refused_rather_than_dropped()
    {
        var first = Packets(MonoFloat, 0, 1);
        var unreadable = new StreamFormat(48_000, 1, 24, SampleEncoding.Pcm);

        Write(first.Concat(Fabricated.TakingOver(
            unreadable,
            [new CapturePacket(
                AudioChannel.Microphone,
                0,
                MonotonicInstant.FromTicks((long)Math.Round(10_000d * (2_000))),
                new byte[unreadable.BytesPerSample * 480])])));

        using var reader = SpoolReader.Open(File);

        var refused = Should.Throw<AudioCaptureException>(() => reader.Packets().ToList());

        refused.Message.ShouldContain("cannot read");

        refused.ShouldNotBeOfType<NoSinglePlaybackException>();
    }

    [Fact]
    public void A_source_that_changed_format_is_not_poured_into_one_playable_file()
    {
        Write(Packets(MonoFloat, 0, 1)
            .Concat(Fabricated.TakingOver(CheapMicrophone, Packets(CheapMicrophone, 2, 3))));

        var refusal = Should.Throw<NoSinglePlaybackException>(() => BlockSpool.ToWav(File)).Message;

        refusal.ShouldContain(File.Name);
        refusal.ShouldContain(MeetingAudio.FileName);

        BlockSpool.PlaybackFor(File).Refresh();
        BlockSpool.PlaybackFor(File).Exists.ShouldBeFalse();
    }

    [Fact]
    public void A_source_whose_replacement_hands_over_the_same_format_still_pours()
    {
        var written = Packets(MonoFloat, 0, 1)
            .Concat(Fabricated.TakingOver(MonoFloat, Packets(MonoFloat, 2, 3)))
            .ToList();

        Write(written);

        var replayed = BlockSpool.ToWav(File);

        replayed.Format.ShouldBe(MonoFloat);
        replayed.Blocks.ShouldBe(written.Count);

        using var played = new WaveFileReader(BlockSpool.PlaybackFor(File).FullName);
        played.Length.ShouldBe(written.Sum(packet => (long)packet.Samples.Length));
    }

    public void Dispose()
    {
        if (folder.Exists)
        {
            folder.Delete(recursive: true);
        }
    }

    private FileInfo File => BlockSpool.FileFor(folder, AudioChannel.Microphone);

    private static List<CapturePacket> Packets(StreamFormat format, double from, double until) =>
        [.. Fabricated.Packets(
            AudioChannel.Microphone,
            format,
            format.SampleRate,
            from,
            until,
            Fabricated.Bursts(0.25),
            packetFrames: format.SampleRate / 100)];

    private void Write(IEnumerable<CapturePacket> packets)
    {
        using var writer = SpoolWriter.Create(File, AudioChannel.Microphone, MonoFloat);
        foreach (var packet in packets)
        {
            writer.Write(packet);
        }
    }

    private void Truncate(long to)
    {
        using var stream = File.Open(FileMode.Open, FileAccess.Write);
        stream.SetLength(to);
    }

    private void Corrupt(long at)
    {
        using var stream = File.Open(FileMode.Open, FileAccess.ReadWrite);
        stream.Position = at;
        var was = stream.ReadByte();
        stream.Position = at;
        stream.WriteByte((byte)(was ^ 0xFF));
    }
}
