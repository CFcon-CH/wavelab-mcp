using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>The steps for Claude Desktop. The user installs and removes the extension there, this only prepares and records it.</summary>
/// <remarks>Every step runs through the dialog, so only one runs at a time and the dialog stays open until it has ended.</remarks>
internal sealed class DesktopSection : StackPanel
{
    private readonly ClientSetup setup;
    private readonly DesktopQuestions questions;
    private readonly Func<Func<Task<string>>, Task> run;

    public DesktopSection(ClientSetup setup, DesktopQuestions questions, Func<Func<Task<string>>, Task> run)
    {
        (this.setup, this.questions, this.run) = (setup, questions, run);
        Spacing = 6;
        Children.AddRange([
            Look.Title(ClaudeDesktopExtension.DisplayName),
            Look.Label(ClientTexts.Preview(setup.Desktop), 12.5, Look.Muted),
            Row((ClientTexts.DesktopPrepare, OnPrepare), (ClientTexts.DesktopCheck, OnCheck), (ClientTexts.DesktopInstalled, OnInstalled)),
            Look.Label(ClientTexts.DesktopRemoval, 12.5, Look.Muted),
            Row((ClientTexts.DesktopOrigin, OnOrigin), (ClientTexts.DesktopRemoved, OnRemoved)),
        ]);
    }

    private static StackPanel Row(params (string Text, EventHandler<RoutedEventArgs> Click)[] steps)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        foreach (var (text, click) in steps)
        {
            var button = new Button { Content = text };
            button.Click += click;
            row.Children.Add(button);
        }
        return row;
    }

    private async void OnPrepare(object? sender, RoutedEventArgs e)
    {
        var answer = questions.Answer;
        await ShowAsync(() => setup.Desktop.Prepare(answer));
        questions.Clear();
    }

    private async void OnCheck(object? sender, RoutedEventArgs e) => await run(CheckAsync);

    private async void OnInstalled(object? sender, RoutedEventArgs e) => await ShowAsync(setup.Desktop.ConfirmInstalled);

    private async void OnOrigin(object? sender, RoutedEventArgs e) => await ShowAsync(setup.Desktop.ShowOrigin);

    private async void OnRemoved(object? sender, RoutedEventArgs e)
    {
        var answer = questions.Answer;
        await ShowAsync(() => setup.Desktop.ConfirmRemoved(answer));
        questions.Clear();
    }

    private Task ShowAsync(Func<ClientResult> step) => run(() => Task.FromResult(ClientTexts.DescribeDesktop(step())));

    private async Task<string> CheckAsync() => ClientTexts.Describe(await setup.Desktop.CheckAsync(ConnectionCheck.Limit).ConfigureAwait(false));
}
