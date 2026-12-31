using Avalonia.Controls;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Symbol next to the clock on Windows, in the menu bar on macOS.</summary>
internal sealed class TrayMenu
{
    private readonly AppIcon icon;
    private readonly Action open;
    private readonly Action quit;
    private readonly NativeMenuItem state = new() { IsEnabled = false };

    public TrayMenu(AppIcon icon, Action open, Action quit)
    {
        this.icon = icon;
        this.open = open;
        this.quit = quit;
        var openItem = new NativeMenuItem(AppTexts.OpenWindow);
        var quitItem = new NativeMenuItem(AppTexts.Quit);
        openItem.Click += OnOpen;
        quitItem.Click += OnQuit;
        Icon = new TrayIcon { Menu = [state, new NativeMenuItemSeparator(), openItem, quitItem] };
        Icon.Clicked += OnOpen;
    }

    public TrayIcon Icon { get; }

    public void Show(WindowContent content)
    {
        state.Header = content.Summary;
        Icon.ToolTipText = $"{AppTexts.AppName}: {content.Summary}";
        Icon.Icon = icon.For(content.State.Tone);
    }

    private void OnOpen(object? sender, EventArgs e) => open();

    private void OnQuit(object? sender, EventArgs e) => quit();
}
