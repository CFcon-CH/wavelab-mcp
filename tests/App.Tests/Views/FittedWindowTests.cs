using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Tests.Clients;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.App.Tests.Views;

public sealed class FittedWindowTests : IDisposable
{
    /// <summary>A screen of 1024 x 800 pixels with a taskbar of 48 pixels, to the right of another one.</summary>
    private static readonly PixelRect Small = new(1920, 0, 1024, 752);
    private readonly ClientFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public Task AnOpenOrderAndANoticeKeepTheMainWindowOnTheScreen(double scaling) => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), Small, scaling);
        PutAtTheBottom(window);

        window.Show(Content(FakeBridgeHost.CreateUnresolved() with { LastFailure = new LastFailure(ErrorCode.QueueFull, FakeBridgeHost.Now) }));
        HeadlessApp.Click(window, AppTexts.CheckBlock);
        Settle();

        AssertInside(window);
        AssertReachable(window, HeadlessApp.ButtonOf(window, AppTexts.Quit));
        var notice = TextOf(window, AppTexts.Describe(BlockCheck.ComparisonNotAvailable));
        Assert.Equal(OperatingSystem.IsWindows(), !notice.GetLogicalAncestors().OfType<ScrollViewer>().Any());
        if (OperatingSystem.IsWindows())
            AssertReachable(window, notice);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    public Task AChosenWayKeepsTheClientsDialogOnTheScreen(double scaling) => HeadlessApp.RunAsync(() =>
    {
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place)) { WorkArea = () => Small };
        Open(dialog, scaling);

        foreach (string way in new[] { ClientTexts.ChooseDesktop, ClientTexts.ChooseCode })
        {
            PutAtTheBottom(dialog);
            ClientsDialogTests.ChooseWay(dialog, way);
            Settle();

            AssertInside(dialog);
            AssertReachable(dialog, HeadlessApp.ButtonOf(dialog, ClientTexts.Close));
            AssertReachable(dialog, TextOf(dialog, ClientTexts.Intro));
            var scroll = dialog.GetLogicalDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
        }
    });

    [Fact]
    public Task AWindowThatTheUserMovedStaysThere() => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), Small, 1);
        var chosen = new PixelPoint(Small.Right - 100, Small.Bottom - 100);

        window.Position = chosen;
        Settle();

        Assert.Equal(chosen, window.Position);
    });

    /// <summary>The native messages are given by hand. Scaling and limits change as on the way to another screen and back.</summary>
    [Fact]
    public Task AWindowInTheHandOfTheUserIsNotMoved() => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), Small, 1);
        var chosen = new PixelPoint(Small.Right - 100, Small.Bottom - 100);

        foreach (double scaling in new[] { 1.5, 1, 1 })
        {
            Send(window, FittedWindow.DragStarted);
            window.Position = chosen;
            window.SetRenderScaling(scaling);
            Settle();
            Assert.Equal(chosen, window.Position);
            Send(window, FittedWindow.DragEnded);
            Settle();
            Assert.Equal(chosen, window.Position);
        }

        window.SetRenderScaling(1.5);
        Settle();
        AssertInside(window);
    });

    [Fact]
    public Task AWindowThatGrewInTheHandOfTheUserIsMovedAtTheEnd() => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), Small, 1.5);
        PutAtTheBottom(window);
        AssertInside(window);
        var before = window.Position;

        Send(window, FittedWindow.DragStarted);
        window.Show(Content(FakeBridgeHost.CreateUnresolved()));
        Settle();
        Assert.Equal(before, window.Position);
        Send(window, FittedWindow.DragEnded);
        Settle();

        Assert.True(window.Position.Y < before.Y);
        AssertInside(window);
        AssertReachable(window, HeadlessApp.ButtonOf(window, AppTexts.Quit));
    });

    [Fact]
    public Task AWindowThatGrewWhileMinimizedIsRestoredOnTheScreen() => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), Small, 1);
        PutAtTheBottom(window);
        var before = window.Position;

        window.WindowState = WindowState.Minimized;
        window.Show(Content(FakeBridgeHost.CreateUnresolved()));
        Settle();
        Assert.Equal(before, window.Position);
        window.WindowState = WindowState.Normal;
        Settle();

        Assert.True(window.Position.Y < before.Y);
        AssertInside(window);
    });

    [Fact]
    public Task AClosedWindowAsksForNoScreen() => HeadlessApp.RunAsync(() =>
    {
        int questions = 0;
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place)) { WorkArea = Ask };
        dialog.Show();
        int before = questions;

        dialog.Close();
        Settle();

        Assert.NotEqual(0, before);
        Assert.Equal(before, questions);

        PixelRect? Ask()
        {
            questions++;
            return Small;
        }
    });

    [Fact]
    public Task WithoutAKnownScreenTheUsualLimitStays() => HeadlessApp.RunAsync(() =>
    {
        var window = OpenMain(FakeBridgeHost.Create(), null, 1);
        Assert.Equal(900, window.MaxHeight);
    });

    [Fact]
    public Task OnWindowsTheScreenIsTheOneTheWindowIsOn() => HeadlessApp.RunAsync(() =>
    {
        var dialog = new ClientsDialog(new ClientSetup(fixture.Place));
        Open(dialog, 1);
        PixelRect? expected = OperatingSystem.IsWindows() ? dialog.Screens.Primary!.WorkingArea : null;
        Assert.Equal(expected, dialog.WorkArea());

        dialog.Position = new PixelPoint(90_000, 90_000);
        Assert.Null(dialog.WorkArea());
    });

    [Theory]
    [InlineData(752, 1, 1008, 721)]
    [InlineData(752, 1.5, 666.667, 470.333)]
    [InlineData(1400, 1, 1008, 900)]
    public void TheLimitLeavesRoomForTheFrame(int height, double scaling, double expectedWidth, double expectedHeight)
    {
        var limit = FittedWindow.LimitFor(new PixelRect(0, 0, 1024, height), scaling, new Size(16, 31));
        Assert.Equal(expectedWidth, limit.Width, 3);
        Assert.Equal(expectedHeight, limit.Height, 3);
    }

    [Theory]
    [InlineData(2000, 100, 700, 500, 2000, 100)]
    [InlineData(2900, 600, 700, 500, 2244, 252)]
    [InlineData(100, -50, 700, 500, 1920, 0)]
    [InlineData(2000, 100, 1400, 800, 1920, 0)]
    public void AWindowIsMovedOnlyAsFarAsNeeded(int x, int y, int width, int height, int expectedX, int expectedY) =>
        Assert.Equal(new PixelPoint(expectedX, expectedY), FittedWindow.Inside(Small, new PixelRect(x, y, width, height)));

    private static WindowContent Content(BridgeSnapshot snapshot) => WindowContent.From(snapshot, TimeZoneInfo.Utc);

    private static MainWindow OpenMain(BridgeSnapshot snapshot, PixelRect? area, double scaling)
    {
        var window = new MainWindow(new FakeBridgeHost(), AppIcon.ForThisComputer(permitted: false), () => { }) { WorkArea = () => area };
        window.Show(Content(snapshot));
        Open(window, scaling);
        return window;
    }

    private static void Open(Window window, double scaling)
    {
        window.SetRenderScaling(scaling);
        window.Show();
        Settle();
    }

    /// <summary>The corner where every growth would end outside the screen.</summary>
    private static void PutAtTheBottom(Window window)
    {
        window.Position = new PixelPoint(Small.Right - BoundsOf(window).Width, Small.Bottom - BoundsOf(window).Height);
        Settle();
    }

    private static void Send(FittedWindow window, uint message)
    {
        bool handled = false;
        Assert.Equal(0, window.OnMessage(0, message, 0, 0, ref handled));
        Assert.False(handled);
    }

    private static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static PixelRect BoundsOf(Window window) => new(window.Position, PixelSize.FromSize(window.ClientSize, window.DesktopScaling));

    private static TextBlock TextOf(Window window, string text) => window.GetLogicalDescendants().OfType<TextBlock>().Single(block => block.Text == text);

    private static void AssertInside(Window window)
    {
        var bounds = BoundsOf(window);
        Assert.True(bounds.Height > 300 && Small.Contains(bounds.TopLeft) && bounds.Right <= Small.Right && bounds.Bottom <= Small.Bottom, $"{bounds}");
    }

    /// <summary>The whole control is in the visible part of the window.</summary>
    private static void AssertReachable(Window window, Control control)
    {
        var top = control.TranslatePoint(default, window)!.Value;
        Assert.True(control.IsEffectivelyVisible && control.Bounds.Height > 0);
        Assert.True(top.X >= 0 && top.X + control.Bounds.Width <= window.ClientSize.Width, $"{top.X} + {control.Bounds.Width} of {window.ClientSize}");
        Assert.True(top.Y >= 0 && top.Y + control.Bounds.Height <= window.ClientSize.Height, $"{top.Y} + {control.Bounds.Height} of {window.ClientSize}");
    }
}
