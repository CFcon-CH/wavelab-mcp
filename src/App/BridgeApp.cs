using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using WaveLab.Mcp.App.Icons;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;
using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.App;

/// <summary>Window and tray for one bridge that is already running. Closing the window only hides it.</summary>
internal sealed class BridgeApp(IBridgeHost host) : Application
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
        var window = new MainWindow(host, icon, () => desktop.Shutdown());
        var tray = new TrayMenu(icon, window.Reopen, () => desktop.Shutdown());
        TrayIcon.SetIcons(this, [tray.Icon]);
        desktop.MainWindow = window;

        var timer = new DispatcherTimer { Interval = RefreshPause };
        timer.Tick += OnTick;
        ShowNow(host.Read());
        timer.Start();

        async void OnTick(object? sender, EventArgs e)
        {
            timer.Stop();
            ShowNow(await Task.Run(host.Read));
            timer.Start();
        }

        void ShowNow(BridgeSnapshot snapshot)
        {
            var content = WindowContent.From(snapshot, TimeZoneInfo.Local);
            window.Show(content);
            tray.Show(content);
        }
    }
}
