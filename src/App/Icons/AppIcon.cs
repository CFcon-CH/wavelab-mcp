using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Icons;

/// <summary>
/// The icon of the local WaveLab installation if it is permitted and readable, otherwise a neutral symbol in the colour of the
/// state. Nothing is copied: neither the repository nor the package contains a foreign icon.
/// </summary>
internal sealed class AppIcon
{
    private const int Size = 32;
    private readonly WindowIcon? local;
    private readonly Dictionary<Tone, WindowIcon> neutral;

    public AppIcon(bool permitted, Func<byte[]?> readLocal, Func<Stream, WindowIcon> decode)
    {
        local = permitted ? Load(readLocal, decode) : null;
        neutral = Enum.GetValues<Tone>().ToDictionary(tone => tone, Draw);
    }

    public bool IsNeutral => local is null;

    public static AppIcon ForThisComputer(bool permitted) =>
        new(permitted, OperatingSystem.IsWindows() ? WindowsIconFile.ReadInstalled : MacIconFile.ReadInstalled, stream => new WindowIcon(stream));

    public WindowIcon For(Tone tone) => local ?? neutral[tone];

    private static WindowIcon? Load(Func<byte[]?> readLocal, Func<Stream, WindowIcon> decode)
    {
        try
        {
            return readLocal() is { } content ? decode(new MemoryStream(content)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static WindowIcon Draw(Tone tone)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size));
        using (var context = bitmap.CreateDrawingContext())
        {
            var pen = new Pen(Look.BrushOf(tone), 3.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            context.DrawGeometry(null, pen, Geometry.Parse("M2,17 L7,17 L11,6 L18,27 L24,10 L26,17 L30,17"));
        }
        return new WindowIcon(bitmap);
    }
}
