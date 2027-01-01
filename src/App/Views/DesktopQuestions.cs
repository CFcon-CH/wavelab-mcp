using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Only the user can see what Claude Desktop has. Nothing is selected in advance.</summary>
internal sealed class DesktopQuestions : StackPanel
{
    private readonly CheckBox notInstalled = new() { Content = ClientTexts.DesktopNotInstalled };
    private readonly StackPanel lists;
    private readonly RadioButton[] options;

    public DesktopQuestions()
    {
        Spacing = 6;
        RadioButton[] extensions = Options(nameof(extensions));
        RadioButton[] servers = Options(nameof(servers));
        options = [.. extensions, .. servers];
        lists = Look.Stack(4, Look.Label(ClientTexts.DesktopExtensions), Row(extensions), Look.Label(ClientTexts.DesktopServers), Row(servers));
        Children.AddRange([Look.Title(ClientTexts.DesktopTitle), Look.Label(ClientTexts.DesktopIntro, brush: Look.Muted), lists, notInstalled]);
        notInstalled.IsCheckedChanged += OnNotInstalledChanged;
    }

    /// <summary>"Absent" only if the user said so for both lists, or if there is no Claude Desktop.</summary>
    public DesktopAnswer Answer
    {
        get
        {
            if (notInstalled.IsChecked == true)
                return DesktopAnswer.Absent;
            var given = options.Where(option => option.IsChecked == true).Select(option => (DesktopAnswer)option.Tag!).ToArray();
            return given.Append(given.Length == 2 ? DesktopAnswer.Absent : DesktopAnswer.NotAnswered).Max();
        }
    }

    /// <summary>The next change needs another look.</summary>
    public void Clear()
    {
        notInstalled.IsChecked = false;
        foreach (var option in options)
            option.IsChecked = false;
    }

    private void OnNotInstalledChanged(object? sender, RoutedEventArgs e) => lists.IsEnabled = notInstalled.IsChecked != true;

    private static RadioButton[] Options(string group) =>
    [
        Option(group, ClientTexts.DesktopAbsent, DesktopAnswer.Absent),
        Option(group, ClientTexts.DesktopPresent, DesktopAnswer.Present),
        Option(group, ClientTexts.DesktopUnsure, DesktopAnswer.Unsure),
    ];

    private static RadioButton Option(string group, string text, DesktopAnswer answer) => new() { GroupName = group, Content = text, Tag = answer };

    private static StackPanel Row(RadioButton[] options)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 18 };
        row.Children.AddRange(options);
        return row;
    }
}
