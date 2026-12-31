using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Colours and small building blocks shared by window and dialog.</summary>
internal static class Look
{
    public static readonly IBrush Background = Brush.Parse("#1d2327");
    public static readonly IBrush Footer = Brush.Parse("#171c1f");
    public static readonly IBrush Line = Brush.Parse("#2c3438");
    public static readonly IBrush Text = Brush.Parse("#e9ece8");
    public static readonly IBrush Muted = Brush.Parse("#93a0a3");
    public static readonly IBrush Active = Brush.Parse("#7fd6a8");
    public static readonly IBrush Notice = Brush.Parse("#2e281b");
    public static readonly IBrush Raised = Brush.Parse("#262d31");

    private static readonly Dictionary<Tone, Color> Tones = new()
    {
        [Tone.Idle] = Color.Parse("#93a0a3"),
        [Tone.Ready] = Color.Parse("#57c08a"),
        [Tone.Blocked] = Color.Parse("#e5a13a"),
    };

    public static Color ColorOf(Tone tone) => Tones[tone];

    public static IBrush BrushOf(Tone tone) => new ImmutableSolidColorBrush(ColorOf(tone));

    public static TextBlock Label(string text = "", double size = 14, IBrush? brush = null, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? Text,
        FontWeight = weight,
        TextWrapping = TextWrapping.Wrap,
    };

    public static TextBlock Title(string text) => Label(text, weight: FontWeight.SemiBold);

    public static StackPanel Stack(double spacing, params Control[] children)
    {
        var stack = new StackPanel { Spacing = spacing };
        stack.Children.AddRange(children);
        return stack;
    }

    /// <summary>The last child fills the space the others leave on the left.</summary>
    public static DockPanel RightOf(Control right, Control left)
    {
        DockPanel.SetDock(right, Dock.Right);
        var panel = new DockPanel();
        panel.Children.AddRange([right, left]);
        return panel;
    }

    public static Border Section(Control content) => new()
    {
        Padding = new Thickness(24, 15),
        BorderBrush = Line,
        BorderThickness = new Thickness(0, 0, 0, 1),
        Child = content,
    };
}
