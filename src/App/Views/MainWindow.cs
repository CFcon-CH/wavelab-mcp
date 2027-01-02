using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.Bridge.Composition;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.App.Views;

/// <summary>Shows the last content it was given. Closing hides it while the bridge runs, otherwise it ends the app.</summary>
internal sealed class MainWindow : FittedWindow, IReadConfirmation
{
    private readonly IBridgeHost host;
    private readonly AppIcon icon;
    private readonly Action<MainWindow> quit;
    private readonly ClientSetup? clients;
    private readonly Ellipse dot = new() { Width = 14, Height = 14 };
    private readonly TextBlock heading = Look.Label(size: 21, weight: FontWeight.SemiBold);
    private readonly TextBlock detail = Look.Label(brush: Look.Muted);
    private readonly TextBlock connections = Fact();
    private readonly TextBlock waveLabLabel = FactLabel("");
    private readonly TextBlock waveLab = Fact();
    private readonly TextBlock bridge = Fact();
    private readonly TextBlock address = Fact();
    private readonly TextBlock queueSummary = FactLabel("");
    private readonly TextBlock queueNote = FactLabel("");
    private readonly StackPanel queueRows = new();
    private readonly StackPanel detachedRows = new();
    private readonly TextBlock failureTime = FactLabel("");
    private readonly TextBlock failureText = Look.Label();
    private readonly TextBlock failureCode = Look.Label(size: 12.5, brush: Look.Muted);
    private readonly StackPanel openRows = new();
    private readonly TextBlock openText = Look.Label();
    private readonly TextBlock openCode = Look.Label(size: 12.5, brush: Look.Muted);
    private readonly TextBlock notice = Look.Label();
    private readonly Border noticeBox;
    private readonly Button checkBlock = new() { Content = AppTexts.CheckBlock };
    private readonly Button setUpReading = new() { Content = AppTexts.SetUpReading };
    private readonly Border detachedSection;
    private readonly Border failureSection;
    private readonly Border openSection;
    private readonly WaveLabOpenSection waveLabOpen;
    private bool staysOpen;

    public MainWindow(IBridgeHost host, AppIcon icon, Action quit, ClientSetup? clients = null, FolderChoice? folders = null)
        : this(host, icon, _ => quit(), clients, folders) { }

    /// <param name="clients">Null: the window does not offer to set up clients.</param>
    /// <param name="folders">Null: the window does not offer to measure.</param>
    public MainWindow(IBridgeHost host, AppIcon icon, Action<MainWindow> quit, ClientSetup? clients = null, FolderChoice? folders = null)
    {
        this.host = host;
        this.icon = icon;
        this.quit = quit;
        this.clients = clients;
        waveLabOpen = new WaveLabOpenSection(host, RefreshAsync);
        PickFolder = AskForFolderAsync;
        Title = AppTexts.AppName;
        Width = 700;
        MinWidth = 480;
        Background = Look.Background;

        noticeBox = new Border
        {
            Background = Look.Notice,
            BorderBrush = Look.BrushOf(Tone.Blocked),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Margin = new Thickness(24, 12),
            Padding = new Thickness(14, 11),
            IsVisible = false,
            Child = notice,
        };
        openSection = Look.Section(Look.Stack(6, Look.Title(AppTexts.OpenOrder), openRows, openText, openCode, checkBlock));
        detachedSection = Look.Section(Look.Stack(6, Look.Title(AppTexts.Detached), detachedRows));
        failureSection = Look.Section(Look.Stack(6, Look.RightOf(failureTime, Look.Title(AppTexts.LastFailure)), failureText, failureCode));
        var footer = CreateFooter();
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(noticeBox, Dock.Bottom);
        var sections = Look.Stack(0, CreateState(), CreateFacts(), Look.Section(waveLabOpen), openSection,
            Look.Section(Look.Stack(6, Look.RightOf(queueSummary, Look.Title(AppTexts.Queue)), queueNote, queueRows)), detachedSection, failureSection);
        if (folders is not null)
            sections.Children.Insert(sections.Children.IndexOf(openSection) + 1, Look.Section(new FolderSection(folders, () => PickFolder())));
        var root = new DockPanel();
        root.Children.AddRange([footer, new ScrollViewer { Content = sections }]);
        if (OperatingSystem.IsWindows())
            root.Children.Insert(1, noticeBox);
        else
            sections.Children.Insert(sections.Children.IndexOf(openSection) + 1, noticeBox);
        Content = root;

        checkBlock.Click += OnCheckBlock;
        setUpReading.Click += OnSetUpReading;
        Closing += OnClosing;
    }

    /// <summary>Asks the user for a folder. Tests answer without the dialog of the system.</summary>
    internal Func<Task<string?>> PickFolder { get; set; }

    public event Action<WindowContent>? Rendered;

    public async Task RefreshAsync() => Show(WindowContent.From(await Task.Run(host.Read), TimeZoneInfo.Local));

    public void Show(WindowContent content)
    {
        Icon = icon.For(content.State.Tone);
        dot.Fill = Look.BrushOf(content.State.Tone);
        heading.Text = content.State.Heading;
        detail.Text = content.State.Detail;
        connections.Text = content.Connections;
        waveLabLabel.Text = content.WaveLabLabel;
        waveLab.Text = content.WaveLab;
        bridge.Text = content.Bridge;
        address.Text = content.Address;
        queueSummary.Text = content.QueueSummary;
        queueNote.Text = content.QueueNote;
        queueNote.IsVisible = content.QueueNote is not null;
        Fill(queueRows, content.Queue);
        Fill(detachedRows, content.Detached);
        detachedSection.IsVisible = content.Detached.Count != 0;
        failureTime.Text = content.LastFailure?.Time;
        failureText.Text = content.LastFailure?.Text;
        failureCode.Text = content.LastFailure?.Code;
        failureSection.IsVisible = content.LastFailure is not null;
        Fill(openRows, content.OpenOrder is { } open ? [open] : []);
        openText.Text = content.OpenOrderError?.Text;
        openCode.Text = content.OpenOrderError?.Code;
        openSection.IsVisible = content.OpenOrder is not null;
        setUpReading.IsVisible = content.OffersReading;
        staysOpen = content.StaysOpen;
        waveLabOpen.Show(content.Opening);
        Rendered?.Invoke(content);
    }

    public void Reopen()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    public Task<bool> AskAsync() => new ReadConfirmationDialog { Icon = Icon }.ShowDialog<bool>(this);

    private async Task<string?> AskForFolderAsync() =>
        FolderSection.PathOf(await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = FolderTexts.Title }));

    private async void OnCheckBlock(object? sender, RoutedEventArgs e)
    {
        checkBlock.IsEnabled = false;
        ShowNotice(AppTexts.CheckingBlock);
        ShowNotice(AppTexts.Describe(await host.CheckBlockAsync()));
        checkBlock.IsEnabled = true;
    }

    private async void OnSetUpReading(object? sender, RoutedEventArgs e)
    {
        setUpReading.IsEnabled = false;
        ShowNotice(AppTexts.Describe(await host.AllowReadingAsync(this)));
        setUpReading.IsEnabled = true;
    }

    private void ShowNotice(string text)
    {
        notice.Text = text;
        noticeBox.IsVisible = true;
    }

    /// <summary>Only the user's click is held back, never the end of the app or of the login session.</summary>
    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (e.CloseReason != WindowCloseReason.WindowClosing)
            return;
        e.Cancel = true;
        if (staysOpen)
            Hide();
        else
            Dispatcher.UIThread.Post(() => quit(this));
    }

    private Border CreateState()
    {
        dot.Margin = new Thickness(0, 0, 16, 0);
        DockPanel.SetDock(dot, Dock.Left);
        setUpReading.VerticalAlignment = VerticalAlignment.Center;
        var texts = Look.RightOf(setUpReading, Look.Stack(2, heading, detail));
        var panel = new DockPanel { Margin = new Thickness(0, 6) };
        panel.Children.AddRange([dot, texts]);
        return Look.Section(panel);
    }

    private Border CreateFacts()
    {
        var facts = new UniformGrid { Rows = 1 };
        facts.Children.AddRange(
        [
            Look.Stack(0, FactLabel(AppTexts.Connections), connections), Look.Stack(0, waveLabLabel, waveLab),
            Look.Stack(0, FactLabel(AppTexts.Bridge), bridge), Look.Stack(0, FactLabel(AppTexts.Address), address),
        ]);
        return Look.Section(facts);
    }

    private Border CreateFooter()
    {
        var button = new Button { Content = AppTexts.Quit };
        button.Click += OnQuit;
        var setUp = new Button { Content = ClientTexts.Title, IsVisible = clients is not null, Margin = new Thickness(0, 0, 10, 0) };
        setUp.Click += OnSetUpClients;
        var hint = Look.Stack(0, FactLabel(AppTexts.QuitHint), FactLabel(AppTexts.NoSteinbergProduct));
        hint.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Background = Look.Footer, Padding = new Thickness(24, 14), Child = Look.RightOf(button, Look.RightOf(setUp, hint)) };
    }

    private void OnQuit(object? sender, RoutedEventArgs e) => quit(this);

    private async void OnSetUpClients(object? sender, RoutedEventArgs e) => await new ClientsDialog(clients!) { Icon = Icon }.ShowDialog(this);

    private static TextBlock Fact() => Look.Label(size: 15, weight: FontWeight.SemiBold);

    private static TextBlock FactLabel(string text) => Look.Label(text, 12.5, Look.Muted);

    private static void Fill(StackPanel panel, IReadOnlyList<ContentRow> rows)
    {
        panel.Children.Clear();
        foreach (var row in rows)
        {
            var state = Look.Label(row.State, brush: row.Active ? Look.Active : Look.Muted);
            state.Width = 76;
            DockPanel.SetDock(state, Dock.Left);
            var line = new DockPanel { Margin = new Thickness(0, 5) };
            line.Children.AddRange([state, Look.RightOf(Look.Label(row.Time, brush: Look.Muted), Look.Label(row.Name))]);
            panel.Children.Add(line);
        }
    }
}
