using System.Globalization;

using NAudio.Wave;

namespace MeetingTranscriber.Audio;

public sealed record StreamFormat(int SampleRate, int Channels, int BitsPerSample, SampleEncoding Encoding)
{
    public int BytesPerSample => BitsPerSample / 8;

    // WASAPI hands formats over as WAVE_FORMAT_EXTENSIBLE; only its PCM and float subformats are read.
    public static StreamFormat Of(WaveFormat format)
    {
        WaveFormat plain;
        try
        {
            plain = format is WaveFormatExtensible extensible ? extensible.ToStandardWaveFormat() : format;
        }
        catch (InvalidOperationException unknown)
        {
            throw new AudioCaptureException($"A device handed over a format this build cannot read: {format}", unknown);
        }

        var encoding = plain.Encoding switch
        {
            WaveFormatEncoding.Pcm => SampleEncoding.Pcm,
            WaveFormatEncoding.IeeeFloat => SampleEncoding.IeeeFloat,
            _ => throw new AudioCaptureException(
                $"A device handed over {plain.Encoding} samples, which this build cannot read."),
        };

        return new StreamFormat(plain.SampleRate, plain.Channels, plain.BitsPerSample, encoding);
    }

    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"{SampleRate} Hz, {Channels} ch, {BitsPerSample} bit {(Encoding is SampleEncoding.IeeeFloat ? "float" : "pcm")}");
}
