using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

using SkiaSharp;

using Svg.Skia;

namespace MeetingTranscriber.Icons;

// Renders every package image and the .ico from Assets/Mark.svg and the two palettes in
// Styles/Theme.xaml. Everything is drawn in memory before any .png in Assets/ is replaced, so a mark that
// does not parse leaves the folder as it was. Three looks: plated (light arcs on paper) for tiles,
// splash, store logo and .ico; altform-unplated (dark arcs, transparent) for a dark taskbar;
// altform-lightunplated (light arcs, transparent) for a light one. Run by hand with `dotnet run`
// after the mark or palette changes; the output is committed, so no build renders anything.
internal static class Program
{
    private static readonly int[] Scales = [100, 125, 150, 200, 400];

    // The sizes the shell asks the taskbar and Start icon at, 100% to 400%.
    private static readonly int[] TargetSizes = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256];

    private static readonly int[] IcoSizes = [16, 20, 24, 32, 40, 48, 64, 256];

    private static int Main()
    {
        var app = Path.Combine(RepositoryRoot(), "src", "MeetingTranscriber.App");
        var assets = Path.Combine(app, "Assets");
        var mark = File.ReadAllText(Path.Combine(assets, "Mark.svg"));
        var light = Palette.Read(Path.Combine(app, "Styles", "Theme.xaml"), "Default");
        var dark = Palette.Read(Path.Combine(app, "Styles", "Theme.xaml"), "Dark");

        var plated = new Look(mark, light, light.Paper);
        var unplated = new Look(mark, dark, Background: null);
        var lightUnplated = new Look(mark, light, Background: null);

        var rendered = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        // The share is of the shorter side taken by the mark's 24-unit box, whose arcs fill about
        // two thirds of it.
        foreach (var scale in Scales)
        {
            int At(int size) => size * scale / 100;
            rendered[$"Square44x44Logo.scale-{scale}.png"] = plated.Draw(At(44), At(44), 1.0);
            rendered[$"Square150x150Logo.scale-{scale}.png"] = plated.Draw(At(150), At(150), 0.8);
            rendered[$"Wide310x150Logo.scale-{scale}.png"] = plated.Draw(At(310), At(150), 0.8);
            rendered[$"StoreLogo.scale-{scale}.png"] = plated.Draw(At(50), At(50), 1.0);
            rendered[$"SplashScreen.scale-{scale}.png"] = plated.Draw(At(620), At(300), 0.6);
        }

        // Larger than plated, because nothing frames it: at 16 px the arcs are 13 px tall.
        foreach (var size in TargetSizes)
        {
            rendered[$"Square44x44Logo.targetsize-{size}_altform-unplated.png"] = unplated.Draw(size, size, 1.2);
            rendered[$"Square44x44Logo.targetsize-{size}_altform-lightunplated.png"] = lightUnplated.Draw(size, size, 1.2);
        }

        rendered["MeetingTranscriber.ico"] = Ico([.. IcoSizes.Select(size => plated.Draw(size, size, 1.1))]);
        rendered["Mark.stamp"] = Encoding.ASCII.GetBytes(Stamp(mark, light, dark) + "\n");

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

    // ApplicationIconTests computes the same hash and fails when the mark or palette moved without
    // this tool being run again.
    private static string Stamp(string mark, Palette light, Palette dark)
    {
        var colours = string.Join(",", new[] { light.Ink, light.Olive, light.Paper, dark.Ink, dark.Olive }.Select(Look.Hex));
        var drawn = mark.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n" + colours;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(drawn)));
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

internal sealed record Palette(SKColor Ink, SKColor Olive, SKColor Paper)
{
    public static Palette Read(string olivo, string theme)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var dictionary = XDocument.Load(olivo).Descendants()
            .Single(element => element.Name.LocalName == "ResourceDictionary" && (string?)element.Attribute(x + "Key") == theme);

        SKColor Brush(string key) => SKColor.Parse((string)dictionary.Elements()
            .Single(element => (string?)element.Attribute(x + "Key") == key)
            .Attribute("Color")!);

        return new Palette(Brush("InkBrush"), Brush("OliveBrush"), Brush("PaperBrush"));
    }
}

// The mark in one theme's colours, over a background or over nothing.
internal sealed record Look(string Mark, Palette Colours, SKColor? Background)
{
    public static string Hex(SKColor colour) => $"#{colour.Red:X2}{colour.Green:X2}{colour.Blue:X2}";

    // A PNG with the mark's box centred and `share` of the shorter side across.
    public byte[] Draw(int width, int height, double share)
    {
        var document = XDocument.Parse(Mark);
        document.Descendants().Single(element => (string?)element.Attribute("id") == "ink").SetAttributeValue("stroke", Hex(Colours.Ink));
        document.Descendants().Single(element => (string?)element.Attribute("id") == "olive").SetAttributeValue("stroke", Hex(Colours.Olive));

        using var svg = new SKSvg();
        var picture = svg.FromSvg(document.ToString()) ?? throw new InvalidOperationException("Mark.svg did not parse.");

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(Background ?? SKColors.Transparent);

        var box = (float)(Math.Min(width, height) * share);
        canvas.Translate((width - box) / 2, (height - box) / 2);
        canvas.Scale(box / picture.CullRect.Width, box / picture.CullRect.Height);
        canvas.Translate(-picture.CullRect.Left, -picture.CullRect.Top);
        canvas.DrawPicture(picture);

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
