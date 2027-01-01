using Avalonia.Controls;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Tests.Icons;

public sealed class AppIconTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("wavelab-b2-icon-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Theory]
    [InlineData("present", false)]
    [InlineData("missing", true)]
    [InlineData("unreadable", true)]
    [InlineData("not permitted", true)]
    public Task WindowAndTrayShowTheLocalIconOnlyIfItIsPermittedAndReadable(string source, bool neutral) => HeadlessApp.RunAsync(() =>
    {
        var local = new WindowIcon(new MemoryStream(IconFixtures.SmallImage));
        int reads = 0;
        var icon = new AppIcon(source != "not permitted", Read, Decode);
        var content = WindowContent.From(FakeBridgeHost.Create(), TimeZoneInfo.Utc);
        var window = new MainWindow(new FakeBridgeHost(), icon, () => { });
        var tray = new TrayMenu(icon, () => { }, () => { });

        window.Show(content);
        tray.Show(content);

        Assert.Equal(neutral, icon.IsNeutral);
        Assert.Equal(!neutral, ReferenceEquals(local, window.Icon));
        Assert.Same(window.Icon, tray.Icon.Icon);
        Assert.NotNull(window.Icon);
        Assert.Equal(source == "not permitted" ? 0 : 1, reads);

        byte[]? Read()
        {
            reads++;
            return source == "missing" ? null : IconFixtures.SmallImage;
        }

        WindowIcon Decode(Stream stream) => source == "unreadable" ? throw new ArgumentException("no image") : local;
    });

    [Fact]
    public Task NeutralSymbolHasOneColourPerTone() => HeadlessApp.RunAsync(() =>
    {
        var icon = AppIcon.ForThisComputer(permitted: false);

        Assert.True(icon.IsNeutral);
        Assert.Equal(3, Enum.GetValues<Tone>().Select(icon.For).Distinct().Count());
    });

    [Fact]
    public Task ComputerWithoutWaveLabGetsTheNeutralSymbol() => HeadlessApp.RunAsync(() =>
        Assert.True(AppIcon.ForThisComputer(permitted: true).IsNeutral));

    [Fact]
    public void WindowsProgramGivesACompleteIconFile()
    {
        Assert.Equal(IconFixtures.ExpectedIcon(), WindowsIconFile.Read(Store("a.exe", IconFixtures.Program(withGroup: true))));
    }

    /// <summary>On Windows the start menu and the taskbar read the .exe. Elsewhere only the assembly with the same resources is built.</summary>
    [Fact]
    public void TheBuiltProgramHasTheNeutralSymbolInEverySize()
    {
        string program = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "WaveLabMcpBridge.exe" : "WaveLabMcpBridge.dll");

        byte[] icon = WindowsIconFile.Read(program)!;

        Assert.Equal([16, 32, 48, 0], Enumerable.Range(0, icon[4]).Select(i => (int)icon[6 + 16 * i]));
        // The first image is a bitmap of 16 x 16 pixels after 40 bytes of header: blue, green, red and opacity.
        byte[][] line = [.. icon.Skip(BitConverter.ToInt32(icon, 18) + 40).Take(16 * 16 * 4).Chunk(4).Where(pixel => pixel[3] == 255)];
        Assert.NotEmpty(line);
        Assert.All(line, pixel =>
        {
            double own = 0.2126 * Linear(pixel[2]) + 0.7152 * Linear(pixel[1]) + 0.0722 * Linear(pixel[0]);
            Assert.True((Linear(0xF3) + 0.05) / (own + 0.05) >= 3, "light taskbar");
            Assert.True((own + 0.05) / (Linear(0x20) + 0.05) >= 3, "dark taskbar");
        });

        static double Linear(byte part) => Math.Pow((part / 255d + 0.055) / 1.055, 2.4);
    }

    [Fact]
    public void WindowsProgramWithoutUsableIconGivesNothing()
    {
        byte[] program = IconFixtures.Program(withGroup: true);

        Assert.Null(WindowsIconFile.Read(Path.Combine(folder, "missing.exe")));
        Assert.Null(WindowsIconFile.Read(Store("none.exe", IconFixtures.Program(withGroup: false))));
        Assert.Null(WindowsIconFile.Read(Store("cut.exe", program[..^20])));
        Assert.Null(WindowsIconFile.Read(Store("text.exe", IconFixtures.SmallImage)));
        Assert.Null(WindowsIconFile.ReadInstalled());
    }

    [Fact]
    public void MacIconGivesItsLargestPngImage()
    {
        byte[] large = IconFixtures.Png(40);
        Store("a.icns", IconFixtures.MacIcon(IconFixtures.Png(20), large, IconFixtures.Png(30), IconFixtures.LargeImage));

        Assert.Equal(large, MacIconFile.ReadFolder(folder));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("no png")]
    [InlineData("other file")]
    [InlineData("cut")]
    public void MacIconWithoutUsableImageGivesNothing(string damage)
    {
        byte[] valid = IconFixtures.MacIcon(IconFixtures.Png(20));
        byte[]? content = damage switch
        {
            "no png" => IconFixtures.MacIcon(IconFixtures.LargeImage),
            "other file" => IconFixtures.Png(20),
            "cut" => valid[..^4],
            _ => null,
        };
        if (content is not null)
            Store("a.icns", content);

        Assert.Null(MacIconFile.ReadFolder(folder));
        Assert.Null(MacIconFile.ReadInstalled());
    }

    private string Store(string name, byte[] content)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, content);
        return path;
    }
}
