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
    private readonly NativeMenu menu = [];
    private readonly List<NativeMenuItem> details = [];

    public TrayMenu(AppIcon icon, Action open, Action quit)
    {
        this.icon = icon;
        this.open = open;
        this.quit = quit;
        var openItem = new NativeMenuItem(AppTexts.OpenWindow);
        var quitItem = new NativeMenuItem(AppTexts.Quit);
        openItem.Click += OnOpen;
        quitItem.Click += OnQuit;
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(openItem);
        menu.Items.Add(quitItem);
        Icon = new TrayIcon { Menu = menu };
        Icon.Clicked += OnOpen;
    }

    public TrayIcon Icon { get; }

    public void Show(WindowContent content)
    {
        ShowDetails(TrayLines.From(content));
        Icon.ToolTipText = $"{AppTexts.AppName}: {content.Summary}";
        Icon.Icon = icon.For(content.State.Tone);
    }

    /// <summary>Keeps the entries and changes only their text, so that a refresh does not disturb an open menu.</summary>
    private void ShowDetails(IReadOnlyList<string> lines)
    {
        while (details.Count > lines.Count)
        {
            menu.Items.Remove(details[^1]);
            details.RemoveAt(details.Count - 1);
        }
        while (details.Count < lines.Count)
        {
            var added = new NativeMenuItem { IsEnabled = false };
            menu.Items.Insert(details.Count, added);
            details.Add(added);
        }
        // A single underscore would mark an access key and disappear.
        for (int i = 0; i < lines.Count; i++)
            details[i].Header = lines[i].Replace("_", "__", StringComparison.Ordinal);
    }

    private void OnOpen(object? sender, EventArgs e) => open();

    private void OnQuit(object? sender, EventArgs e) => quit();
}
