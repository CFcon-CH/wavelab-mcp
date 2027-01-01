using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WaveLab.Mcp.App.Views;

/// <summary>
/// A window as high as its content. On Windows it is never larger than the working area of its screen, and if the content grows,
/// it stays inside that area. A window the user moves or resizes is left where it is.
/// </summary>
internal abstract class FittedWindow : Window
{
    /// <summary>WM_ENTERSIZEMOVE and WM_EXITSIZEMOVE: the user holds the title bar or an edge in between.</summary>
    internal const uint DragStarted = 0x0231;
    internal const uint DragEnded = 0x0232;
    private const double Highest = 900;
    private bool opened;
    private bool dragged;
    private (double Scaling, double Height) atStart;

    protected FittedWindow()
    {
        WorkArea = OperatingSystem.IsWindows() ? ReadWorkArea : static () => null;
        MaxHeight = Highest;
        SizeToContent = SizeToContent.Height;
        Opened += OnOpened;
        Closed += OnClosed;
        ScalingChanged += OnScaled;
        PositionChanged += OnMoved;
        Resized += OnSized;
        Win32Properties.AddWndProcHookCallback(this, OnMessage);
    }

    /// <summary>The working area of the screen in its pixels, null if there is none or the system is not Windows. Tests set a small one.</summary>
    internal Func<PixelRect?> WorkArea { get; set; }

    /// <param name="frame">Title bar and borders, which the size of a window does not include.</param>
    internal static Size LimitFor(PixelRect area, double scaling, Size frame)
    {
        var free = area.Size.ToSize(scaling) - frame;
        return free.WithHeight(Math.Min(Highest, free.Height));
    }

    /// <summary>A window that is larger than the area starts at its top left corner.</summary>
    internal static PixelPoint Inside(PixelRect area, PixelRect window) => new(
        Math.Max(area.X, Math.Min(window.X, area.Right - window.Width)),
        Math.Max(area.Y, Math.Min(window.Y, area.Bottom - window.Height)));

    /// <summary>
    /// On the way to another screen scaling and limits change, which must not move the window out of the user's hand. The end is
    /// noted only after the changes that are still waiting.
    /// </summary>
    internal nint OnMessage(nint window, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == DragStarted)
            StartDrag();
        if (message == DragEnded)
            Dispatcher.UIThread.Post(EndDrag, DispatcherPriority.Background);
        return 0;
    }

    /// <summary>A minimized window may have grown before it is restored.</summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
            Dispatcher.UIThread.Post(MoveInside);
    }

    private PixelRect? ReadWorkArea() => Screens.ScreenFromWindow(this)?.WorkingArea;

    private void StartDrag()
    {
        dragged = true;
        atStart = (DesktopScaling, ClientSize.Height);
    }

    /// <summary>Content that grew in the meantime is corrected now. Another scaling changes the height too, that is no growth.</summary>
    private void EndDrag()
    {
        dragged = false;
        if (Math.Abs(DesktopScaling - atStart.Scaling) < 0.01 && ClientSize.Height > atStart.Height)
            MoveInside();
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        opened = true;
        LimitSize();
        Dispatcher.UIThread.Post(MoveInside);
    }

    /// <summary>A late change of size may still arrive, but there is no screen to ask for any more.</summary>
    private void OnClosed(object? sender, EventArgs e) => opened = false;

    private void OnScaled(object? sender, EventArgs e)
    {
        LimitSize();
        Dispatcher.UIThread.Post(MoveInside);
    }

    private void OnMoved(object? sender, PixelPointEventArgs e) => LimitSize();

    private void OnSized(object? sender, WindowResizedEventArgs e)
    {
        LimitSize();
        if (e.Reason == WindowResizeReason.Layout)
            Dispatcher.UIThread.Post(MoveInside);
    }

    /// <summary>The size of the frame is known only after the window has been opened.</summary>
    private void LimitSize()
    {
        if (!opened || WorkArea() is not { } area)
            return;
        var limit = LimitFor(area, DesktopScaling, FrameSize.GetValueOrDefault(ClientSize) - ClientSize);
        MaxWidth = limit.Width;
        MaxHeight = limit.Height;
    }

    /// <summary>Runs after the platform has finished the change of size or state.</summary>
    private void MoveInside()
    {
        if (opened && !dragged && WindowState == WindowState.Normal && WorkArea() is { } area)
            Position = Inside(area, new PixelRect(Position, PixelSize.FromSize(FrameSize.GetValueOrDefault(ClientSize), DesktopScaling)));
    }
}
