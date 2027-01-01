using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Shows what would be changed at each client and does it only after a click.</summary>
internal sealed class ClientsDialog : Window
{
    private readonly ClientSetup setup;
    private readonly DesktopQuestions questions = new();
    private readonly StackPanel sections;
    private readonly TextBlock result = Look.Label(ClientTexts.Intro);

    public ClientsDialog(ClientSetup setup)
    {
        this.setup = setup;
        result.Name = nameof(result);
        Title = $"{AppTexts.AppName}: {ClientTexts.Title}";
        Width = 760;
        MaxHeight = 900;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Background;

        var check = ButtonFor(ClientTexts.Check, OnCheck);
        check.HorizontalAlignment = HorizontalAlignment.Left;
        sections = Look.Stack(0,
            Look.Section(Look.Stack(12, questions, CreateClient(setup.Claude, ClientTexts.ClaudeScope, OnAddClaude, OnRemoveClaude))),
            Look.Section(CreateClient(setup.Codex, ClientTexts.CodexScope, OnAddCodex, OnRemoveCodex)),
            Look.Section(Look.Stack(6, Look.Title(ClientTexts.CheckTitle), Look.Label(ClientTexts.CheckIntro, brush: Look.Muted), check)));
        var close = ButtonFor(ClientTexts.Close, OnClose);
        close.IsCancel = true;
        var footer = new Border { Background = Look.Footer, Padding = new Thickness(24, 14), Child = Look.RightOf(close, result) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var root = new DockPanel();
        root.Children.AddRange([footer, new ScrollViewer { Content = sections }]);
        Content = root;
        Closing += OnClosing;
    }

    private static StackPanel CreateClient(Client client, string scope, EventHandler<RoutedEventArgs> add, EventHandler<RoutedEventArgs> remove)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.AddRange([ButtonFor(ClientTexts.Add(client), add), ButtonFor(ClientTexts.Remove(client), remove)]);
        return Look.Stack(6, Look.Title(client.DisplayName), Look.Label(scope, brush: Look.Muted),
            Look.Label(ClientTexts.Preview(client), 12.5, Look.Muted), buttons);
    }

    private static Button ButtonFor(string text, EventHandler<RoutedEventArgs> click)
    {
        var button = new Button { Content = text };
        button.Click += click;
        return button;
    }

    private async void OnAddClaude(object? sender, RoutedEventArgs e)
    {
        var answer = questions.Answer;
        await ShowAsync(setup.Claude, () => setup.AddClaudeAsync(answer));
        questions.Clear();
    }

    private async void OnRemoveClaude(object? sender, RoutedEventArgs e) => await ShowAsync(setup.Claude, setup.Claude.RemoveAsync);

    private async void OnAddCodex(object? sender, RoutedEventArgs e) => await ShowAsync(setup.Codex, setup.Codex.AddAsync);

    private async void OnRemoveCodex(object? sender, RoutedEventArgs e) => await ShowAsync(setup.Codex, setup.Codex.RemoveAsync);

    private async void OnCheck(object? sender, RoutedEventArgs e)
    {
        Begin();
        End(ClientTexts.Describe(await Task.Run(setup.CheckAsync)));
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// A second dialog could start another step, so this one stays until its step has ended, also if the main window closes.
    /// The end of the app or of the login session is not held back.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e) =>
        e.Cancel = !sections.IsEnabled && e.CloseReason != WindowCloseReason.OSShutdown;

    /// <summary>Files and commands may take a while, for example on a network drive. Only one step runs at a time.</summary>
    private async Task ShowAsync(Client client, Func<Task<ClientResult>> change)
    {
        Begin();
        End(ClientTexts.Describe(client, await Task.Run(change)));
    }

    private void Begin()
    {
        sections.IsEnabled = false;
        result.Text = ClientTexts.Working;
    }

    private void End(string text)
    {
        result.Text = text;
        sections.IsEnabled = true;
    }
}
