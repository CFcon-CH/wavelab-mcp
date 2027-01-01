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
    private readonly RadioButton chooseDesktop = Choice(ClientTexts.ChooseDesktop);
    private readonly RadioButton chooseCode = Choice(ClientTexts.ChooseCode);
    private readonly StackPanel ways;
    private readonly DesktopSection desktop;
    private readonly StackPanel code;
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
        desktop = new DesktopSection(setup, questions, RunAsync);
        code = CreateClient(setup.Claude, OnAddClaude, OnRemoveClaude);
        ways = Look.Stack(12, questions, desktop, code);
        ways.IsVisible = false;
        chooseDesktop.IsCheckedChanged += OnChoice;
        chooseCode.IsCheckedChanged += OnChoice;
        var choice = Look.Stack(4, Look.Title(ClientTexts.ChoiceTitle), Look.Label(ClientTexts.ChoiceIntro, brush: Look.Muted), chooseDesktop, chooseCode);
        var codex = CreateClient(setup.Codex, OnAddCodex, OnRemoveCodex);
        codex.Children.Insert(1, Look.Label(ClientTexts.CodexScope, brush: Look.Muted));
        sections = Look.Stack(0,
            Look.Section(Look.Stack(12, choice, ways)),
            Look.Section(codex),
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

    private static RadioButton Choice(string text) => new() { GroupName = "way", Content = text };

    private static StackPanel CreateClient(Client client, EventHandler<RoutedEventArgs> add, EventHandler<RoutedEventArgs> remove)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.AddRange([ButtonFor(ClientTexts.Add(client), add), ButtonFor(ClientTexts.Remove(client), remove)]);
        return Look.Stack(6, Look.Title(client.DisplayName), Look.Label(ClientTexts.Preview(client), 12.5, Look.Muted), buttons);
    }

    private static Button ButtonFor(string text, EventHandler<RoutedEventArgs> click)
    {
        var button = new Button { Content = text };
        button.Click += click;
        return button;
    }

    /// <summary>Nothing is chosen in advance. Only the steps of the chosen way are shown.</summary>
    private void OnChoice(object? sender, RoutedEventArgs e)
    {
        ways.IsVisible = true;
        desktop.IsVisible = chooseDesktop.IsChecked == true;
        code.IsVisible = chooseCode.IsChecked == true;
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

    private async void OnCheck(object? sender, RoutedEventArgs e) => await RunAsync(CheckAsync);

    private async Task<string> CheckAsync() => ClientTexts.Describe(await setup.CheckAsync().ConfigureAwait(false));

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// A second dialog could start another step, so this one stays until its step has ended, also if the main window closes.
    /// The end of the app or of the login session is not held back.
    /// </summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e) =>
        e.Cancel = !sections.IsEnabled && e.CloseReason != WindowCloseReason.OSShutdown;

    /// <summary>Files and commands may take a while, for example on a network drive. Only one step runs at a time.</summary>
    private async Task RunAsync(Func<Task<string>> step)
    {
        sections.IsEnabled = false;
        result.Text = ClientTexts.Working;
        result.Text = await Task.Run(step);
        sections.IsEnabled = true;
    }

    private Task ShowAsync(Client client, Func<Task<ClientResult>> change)
    {
        return RunAsync(DescribeAsync);

        async Task<string> DescribeAsync() => ClientTexts.Describe(client, await change().ConfigureAwait(false));
    }
}
