using System.Globalization;

using NAudio.Wave;

namespace MeetingTranscriber.Audio;

public sealed record StreamFormat(int SampleRate, int Channels, int BitsPerSample, SampleEncoding Encoding)
{
    public int BytesPerSample => BitsPerSample / 8;

    public static StreamFormat Of(WaveFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        var plain = format is WaveFormatExtensible extensible ? Plain(extensible) : format;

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

    private static WaveFormat Plain(WaveFormatExtensible extensible)
    {
        try
        {
            return extensible.ToStandardWaveFormat();
        }
        catch (InvalidOperationException unknown)
        {
            throw new AudioCaptureException(
                $"A device handed over a format this build cannot read: {extensible}", unknown);
        }
    }
}
