using Avalonia.Controls;
using Avalonia.Controls.Platform;

namespace WaveLab.Mcp.App.Tests;

internal static class TrayActions
{
    public static NativeMenuItem ItemOf(TrayIcon tray, string text) =>
        tray.Menu!.Items.OfType<NativeMenuItem>().Single(item => item.Header == text);

    public static IEnumerable<string?> TextsOf(TrayIcon tray) => tray.Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header);

    /// <summary>What the operating system triggers when the user picks an entry.</summary>
    public static void Click(TrayIcon tray, string text) => ((INativeMenuItemExporterEventsImplBridge)ItemOf(tray, text)).RaiseClicked();
}
