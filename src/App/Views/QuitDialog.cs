using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

internal enum QuitAnswer
{
    Back,
    KeepRunning,
    EmergencyExit,
}

internal sealed class QuitDialog : Window
{
    public QuitDialog(bool offerEmergencyExit)
    {
        Title = AppTexts.Quit;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Background;

        var back = new Button { Content = AppTexts.Back, IsCancel = true };
        var keepRunning = new Button { Content = AppTexts.KeepRunning, IsDefault = true };
        back.Click += (_, _) => Close(QuitAnswer.Back);
        keepRunning.Click += (_, _) => Close(QuitAnswer.KeepRunning);
        Opened += (_, _) => keepRunning.Focus();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        buttons.Children.AddRange([back, keepRunning]);
        var content = Look.Stack(14, Look.Label(AppTexts.QuitExplanation), buttons);
        if (offerEmergencyExit)
        {
            content.Children.Insert(1, Look.Label(AppTexts.QuitWarning, brush: Look.BrushOf(Tone.Blocked)));
            var emergency = new Button { Content = AppTexts.EmergencyExit };
            emergency.Click += (_, _) => Close(QuitAnswer.EmergencyExit);
            buttons.Children.Insert(0, emergency);
        }
        content.Margin = new Thickness(26, 22, 26, 24);
        Content = content;
    }
}
