using Avalonia.Controls;
using Avalonia.Interactivity;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.Bridge.Composition;

namespace WaveLab.Mcp.App.Views;

internal sealed class WaveLabOpenSection : StackPanel
{
    private readonly IBridgeHost host;
    private readonly Func<Task> refresh;
    private readonly Button open = new() { Content = AppTexts.OpenWaveLab, IsEnabled = false };
    private readonly TextBlock status = Look.Label(brush: Look.Muted);
    private readonly TextBlock restart = Look.Label("Bitte die Bridge beenden und neu starten.", brush: Look.Muted);
    private WaveLabOpening opening;
    private bool requesting;

    public WaveLabOpenSection(IBridgeHost host, Func<Task> refresh)
    {
        this.host = host;
        this.refresh = refresh;
        Spacing = 6;
        Children.AddRange([open, status, restart]);
        open.Click += OnOpen;
        Show(WaveLabOpening.Unavailable);
    }

    public void Show(WaveLabOpening state)
    {
        opening = state;
        string text = state switch
        {
            WaveLabOpening.Unavailable => "WaveLab ist in dieser Fassung noch nicht erreichbar.",
            WaveLabOpening.Starting => "WaveLab wird geöffnet …",
            WaveLabOpening.Connected => "WaveLab ist verbunden.",
            WaveLabOpening.ConnectedHidden => "WaveLab läuft, aber kein Hauptfenster ist sichtbar. Kein weiterer Start möglich.",
            WaveLabOpening.Closed => "WaveLab ist geschlossen",
            WaveLabOpening.RestartRequired => "WaveLab beendet – Bridge neu starten",
            WaveLabOpening.ReleaseUnconfirmed => "Freigabe unbestätigt",
            WaveLabOpening.Blocked => "WaveLab kann zurzeit nicht geöffnet werden.",
            WaveLabOpening.Unknown => "WaveLab-Zustand unklar – kein weiterer Start.",
            _ => "",
        };
        status.Text = text;
        status.IsVisible = text.Length != 0;
        restart.IsVisible = state == WaveLabOpening.ReleaseUnconfirmed;
        UpdateButton();
    }

    private void UpdateButton() => open.IsEnabled = !requesting && opening is WaveLabOpening.CanOpen or WaveLabOpening.Closed;

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        if (!open.IsEnabled)
            return;
        requesting = true;
        UpdateButton();
        try
        {
            await host.OpenWaveLabAsync();
            await refresh();
        }
        finally
        {
            requesting = false;
            UpdateButton();
        }
    }
}
