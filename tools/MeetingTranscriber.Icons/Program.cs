using SkiaSharp;

using Svg.Skia;

namespace MeetingTranscriber.Icons;

// Renders every package image and the .ico from Assets/Mark.svg as drawn. The mark carries its own
// tile, so plated, altform-unplated and altform-lightunplated are the same image on a transparent
// background. Everything is drawn in memory before any .png in Assets/ is replaced, so a mark that does
// not parse leaves the folder as it was. Run by hand with `dotnet run` after the mark changes; the
// output is committed, so no build renders anything.
internal static class Program
{
    private static readonly int[] Scales = [100, 125, 150, 200, 400];

    // The sizes the shell asks the taskbar and Start icon at, 100% to 400%.
    private static readonly int[] TargetSizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256];

    private static readonly int[] IcoSizes = [16, 20, 24, 32, 48, 256];

    private static int Main()
    {
        var assets = Path.Combine(RepositoryRoot(), "src", "MeetingTranscriber.App", "Assets");
        using var svg = new SKSvg();
        var mark = svg.Load(Path.Combine(assets, "Mark.svg")) ?? throw new InvalidOperationException("Mark.svg did not parse.");

        var rendered = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        // The share is of the shorter side taken by the mark's tile.
        foreach (var scale in Scales)
        {
            int At(int size) => size * scale / 100;
            rendered[$"Square44x44Logo.scale-{scale}.png"] = Draw(mark, At(44), At(44), 0.875);
            rendered[$"Square150x150Logo.scale-{scale}.png"] = Draw(mark, At(150), At(150), 0.66);
            rendered[$"Wide310x150Logo.scale-{scale}.png"] = Draw(mark, At(310), At(150), 0.66);
            rendered[$"StoreLogo.scale-{scale}.png"] = Draw(mark, At(50), At(50), 0.875);
            rendered[$"SplashScreen.scale-{scale}.png"] = Draw(mark, At(620), At(300), 0.5);
        }

        foreach (var size in TargetSizes)
        {
            var icon = Draw(mark, size, size, 0.875);
            rendered[$"Square44x44Logo.targetsize-{size}_altform-unplated.png"] = icon;
            rendered[$"Square44x44Logo.targetsize-{size}_altform-lightunplated.png"] = icon;
        }

        rendered["MeetingTranscriber.ico"] = Ico([.. IcoSizes.Select(size => Draw(mark, size, size, 0.875))]);

        foreach (var stale in Directory.EnumerateFiles(assets, "*.png"))
        {
            File.Delete(stale);
        }

        foreach (var (name, bytes) in rendered)
        {
            File.WriteAllBytes(Path.Combine(assets, name), bytes);
            Console.WriteLine(name);
        }

        return 0;
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(Environment.CurrentDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "MeetingTranscriber.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Run this from inside the repository: no MeetingTranscriber.slnx above the current folder.");
    }

    // A PNG with the mark's 44-unit tile (at 2,2 in its 48-unit box) centred, `share` of the shorter
    // side across. The margins are whole, equal pixels, so the tile's edges stay sharp at 16 px.
    private static byte[] Draw(SKPicture mark, int width, int height, double share)
    {
        var shorter = Math.Min(width, height);
        var tile = shorter - (2 * (int)Math.Round(shorter * (1 - share) / 2));
        var scale = tile / 44f;

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(((width - tile) / 2f) - (2 * scale), ((height - tile) / 2f) - (2 * scale));
        canvas.Scale(scale);
        canvas.DrawPicture(mark);

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    // An .ico whose every image is a PNG, which Windows has read since Vista.
    private static byte[] Ico(byte[][] images)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)images.Length);

        var offset = 6 + (16 * images.Length);
        foreach (var png in images)
        {
            // Width from the PNG's IHDR; 0 stands for 256.
            var side = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            writer.Write((byte)(side >= 256 ? 0 : side));
            writer.Write((byte)(side >= 256 ? 0 : side));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }

        foreach (var png in images)
        {
            writer.Write(png);
        }

        return stream.ToArray();
    }
}
