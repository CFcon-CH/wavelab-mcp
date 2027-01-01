using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WaveLab.Mcp.App.Views;

/// <summary>
/// A window as high as its content, but never higher than the working area of its screen. If the content grows, the window stays
/// inside that area. A window the user moves or resizes is left where it is.
/// </summary>
internal abstract class FittedWindow : Window
{
    private const double Highest = 900;
    private bool opened;

    protected FittedWindow()
    {
        WorkArea = ReadWorkArea;
        MaxHeight = Highest;
        SizeToContent = SizeToContent.Height;
        Opened += OnOpened;
        Closed += OnClosed;
        ScalingChanged += OnScaled;
        PositionChanged += OnMoved;
        Resized += OnSized;
    }

    /// <summary>The working area of the screen in its pixels, null if there is none. Tests set a small one.</summary>
    internal Func<PixelRect?> WorkArea { get; set; }

    /// <param name="frame">Height of the title bar and borders, which the height of a window does not include.</param>
    internal static double LimitFor(PixelRect area, double scaling, double frame) => Math.Min(Highest, area.Height / scaling - frame);

    /// <summary>A window that is larger than the area starts at its top left corner.</summary>
    internal static PixelPoint Inside(PixelRect area, PixelRect window) => new(
        Math.Max(area.X, Math.Min(window.X, area.Right - window.Width)),
        Math.Max(area.Y, Math.Min(window.Y, area.Bottom - window.Height)));

    /// <summary>A minimized window may have grown before it is restored.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
            Dispatcher.UIThread.Post(MoveInside);
    }

    private PixelRect? ReadWorkArea() => Screens.ScreenFromWindow(this)?.WorkingArea;

    private void OnOpened(object? sender, EventArgs e)
    {
        opened = true;
        LimitHeight();
        Dispatcher.UIThread.Post(MoveInside);
    }

    /// <summary>A late change of size may still arrive, but there is no screen to ask for any more.</summary>
    private void OnClosed(object? sender, EventArgs e) => opened = false;

    private void OnScaled(object? sender, EventArgs e)
    {
        LimitHeight();
        Dispatcher.UIThread.Post(MoveInside);
    }

    private void OnMoved(object? sender, PixelPointEventArgs e) => LimitHeight();

    private void OnSized(object? sender, WindowResizedEventArgs e)
    {
        LimitHeight();
        if (e.Reason == WindowResizeReason.Layout)
            Dispatcher.UIThread.Post(MoveInside);
    }

    /// <summary>The size of the frame is known only after the window has been opened.</summary>
    private void LimitHeight()
    {
        if (opened && WorkArea() is { } area)
            MaxHeight = LimitFor(area, DesktopScaling, FrameSize.GetValueOrDefault(ClientSize).Height - ClientSize.Height);
    }

    /// <summary>Runs after the platform has finished the change of size or state.</summary>
    private void MoveInside()
    {
        if (opened && WindowState == WindowState.Normal && WorkArea() is { } area)
            Position = Inside(area, new PixelRect(Position, PixelSize.FromSize(FrameSize.GetValueOrDefault(ClientSize), DesktopScaling)));
    }
}
