using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.App;

/// <summary>Window and tray for one bridge that is already running. Closing the window only hides it.</summary>
internal sealed class BridgeApp(IBridgeHost host, FolderChoice? folders = null) : Application
{
    private static readonly TimeSpan RefreshPause = TimeSpan.FromSeconds(1);

    public override void Initialize()
    {
        Name = AppTexts.AppName;
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // A test session has no desktop. It creates the views itself.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            Open(desktop);
        base.OnFrameworkInitializationCompleted();
    }

    private void Open(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // It is not settled whether the icon of the local WaveLab may be used.
        var icon = AppIcon.ForThisComputer(permitted: false);
        // The setup of the clients is decided for Windows only.
        var clients = OperatingSystem.IsWindows() ? new ClientSetup(ClientPlace.ForThisComputer()) : null;
        var (window, tray) = CreateUi(icon, () => desktop.Shutdown(), clients);
        TrayIcon.SetIcons(this, [tray.Icon]);
        desktop.MainWindow = window;

        var timer = new DispatcherTimer { Interval = RefreshPause };
        timer.Tick += OnTick;
        window.Show(WindowContent.From(host.Read(), TimeZoneInfo.Local));
        timer.Start();

        async void OnTick(object? sender, EventArgs e)
        {
            timer.Stop();
            await window.RefreshAsync();
            timer.Start();
        }
    }

    internal (MainWindow Window, TrayMenu Tray) CreateUi(AppIcon icon, Action shutdown, ClientSetup? clients = null)
    {
        bool quitInProgress = false;
        var window = new MainWindow(host, icon, RequestQuit, clients, folders);
        var tray = new TrayMenu(icon, window.Reopen, () => RequestQuit(window));
        window.Rendered += tray.Show;
        return (window, tray);

        async void RequestQuit(MainWindow owner)
        {
            if (quitInProgress)
                return;
            quitInProgress = true;
            try
            {
                var decision = host.RequestQuit(force: false);
                if (decision == WaveLabQuit.Allowed)
                {
                    shutdown();
                    return;
                }

                bool wasVisible = owner.IsVisible;
                var previousState = owner.WindowState;
                if (!wasVisible || previousState == WindowState.Minimized)
                    owner.Reopen();
                var dialog = new QuitDialog(decision == WaveLabQuit.OfferEmergencyExit) { Icon = owner.Icon };
                var answer = await dialog.ShowDialog<QuitAnswer>(owner);
                if (answer == QuitAnswer.EmergencyExit && host.RequestQuit(force: true) == WaveLabQuit.Allowed)
                {
                    shutdown();
                    return;
                }

                if (answer == QuitAnswer.KeepRunning || !wasVisible)
                    owner.Hide();
                else
                    owner.WindowState = previousState;
            }
            finally
            {
                quitInProgress = false;
            }
        }
    }
}
