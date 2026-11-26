using System.Text;

namespace MeetingTranscriber.Testing;

public static class ForeignWav
{
    private const int BitsPerSample = 16;

    public static FileInfo Steady(FileInfo file, int rate, int frames, params float[] levels)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(levels);

        var frame = new byte[levels.Length * (BitsPerSample / 8)];
        for (var channel = 0; channel < levels.Length; channel++)
        {
            var value = (short)(levels[channel] * short.MaxValue);
            frame[channel * 2] = (byte)(value & 0xFF);
            frame[(channel * 2) + 1] = (byte)((value >> 8) & 0xFF);
        }

        var audio = new byte[frame.Length * frames];
        for (var at = 0; at < audio.Length; at += frame.Length)
        {
            frame.CopyTo(audio, at);
        }

        return Write(file, rate, levels.Length, BitsPerSample, audio.Length, audio);
    }

    public static FileInfo Truncated(
        FileInfo file, int rate, int channels, int declared, int present) =>
        Write(file, rate, channels, BitsPerSample, declared, Quiet(present));

    public static FileInfo AtNoRate(FileInfo file, int channels, int bytes) =>
        Write(file, 0, channels, BitsPerSample, bytes, Quiet(bytes));

    public static FileInfo Wide(FileInfo file, int rate, int channels, int frames)
    {
        const int wide = 24;
        var bytes = frames * channels * (wide / 8);
        return Write(file, rate, channels, wide, bytes, Quiet(bytes));
    }

    private static FileInfo Write(
        FileInfo file, int rate, int channels, int bitsPerSample, int declared, byte[] audio)
    {
        var blockAlign = channels * (bitsPerSample / 8);

        using (var stream = file.Open(FileMode.Create, FileAccess.Write, FileShare.None))
        using (var wav = new BinaryWriter(stream, Encoding.ASCII))
        {
            wav.Write("RIFF"u8);
            wav.Write(36 + declared);
            wav.Write("WAVE"u8);

            wav.Write("fmt "u8);
            wav.Write(16);
            wav.Write((short)1);
            wav.Write((short)channels);
            wav.Write(rate);
            wav.Write(rate * blockAlign);
            wav.Write((short)blockAlign);
            wav.Write((short)bitsPerSample);

            wav.Write("data"u8);
            wav.Write(declared);
            wav.Write(audio);
        }

        file.Refresh();
        return file;
    }

    private static byte[] Quiet(int bytes)
    {
        var audio = new byte[bytes];
        for (var index = 0; index + 1 < audio.Length; index += 2)
        {
            audio[index + 1] = 0x10;
        }

        return audio;
    }
}
