using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Asks once before reading is allowed. Closing it in any other way means no.</summary>
internal sealed class ReadConfirmationDialog : Window
{
    private readonly CheckBox confirmed = new() { Content = Look.Label(AppTexts.ConfirmCheck) };
    private readonly Button allow = new() { Content = AppTexts.ConfirmAllow, IsEnabled = false };

    public ReadConfirmationDialog()
    {
        Title = AppTexts.AppName;
        Width = 700;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Background;

        var cancel = new Button { Content = AppTexts.Cancel, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.AddRange([cancel, allow]);
        var risks = Look.Stack(4, [.. AppTexts.ConfirmRisks.Select(risk => Look.Label($"•  {risk}"))]);
        var content = Look.Stack(14, Look.Label(AppTexts.ConfirmTitle, 20, weight: Avalonia.Media.FontWeight.SemiBold),
            Look.Label(AppTexts.ConfirmIntro), risks,
            new Border { Background = Look.Raised, CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 8), Child = confirmed }, buttons);
        content.Margin = new Thickness(26, 22, 26, 24);
        Content = content;

        confirmed.IsCheckedChanged += OnConfirmedChanged;
        cancel.Click += OnCancel;
        allow.Click += OnAllow;
    }

    private void OnConfirmedChanged(object? sender, RoutedEventArgs e) => allow.IsEnabled = confirmed.IsChecked == true;

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);

    private void OnAllow(object? sender, RoutedEventArgs e) => Close(true);
}
