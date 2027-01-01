using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using WaveLab.Mcp.App.Tests.Loudness;
using WaveLab.Mcp.App.Texts;
using WaveLab.Mcp.App.Views;

namespace WaveLab.Mcp.App.Tests;

/// <summary>
/// The program as its own process. A scripted user works through the real window and tray and reports what happened. Everything
/// stays on the first thread, because the module is still being initialised.
/// </summary>
internal static class ChildRoles
{
    public const string Variable = "WAVELAB_B2_ROLE";
    public const string Real = "real";
    public const string Headless = "headless";

    /// <summary>No window, only the adapter with fewer rights.</summary>
    public const string LowIntegrityAdapter = "low";

    /// <summary>Long enough for one refresh of the window.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5);

    [ModuleInitializer]
    internal static void Run()
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { } role)
            return;
        if (role == LowIntegrityAdapter && OperatingSystem.IsWindows())
            Environment.Exit(LowIntegrity.RunAdapter());
        Control.LoadedEvent.AddClassHandler<MainWindow>(Play);
        var host = new FakeBridgeHost();
        int code = role == Real ? Program.Main([]) : Program.Run(host, HeadlessApp.UseHeadless, []);
        Console.WriteLine($"ended {host.Stops}");
        Environment.Exit(code);
    }

    private static void Play(MainWindow window, RoutedEventArgs e)
    {
        var tray = TrayIcon.GetIcons(Application.Current!)!.Single();
        var steps = new Queue<Action>(
        [
            () => Report("start"),
            () => Console.WriteLine($"measuring {window.GetLogicalDescendants().OfType<FolderSection>().Count()}"),
            () => Console.WriteLine($"reading {window.GetLogicalDescendants().OfType<Button>().Count(
                button => Equals(button.Content, AppTexts.SetUpReading) && button.IsVisible)}"),
            window.Close,
            () => Report("closed"),
            () => TrayActions.Click(tray, AppTexts.OpenWindow),
            () => Report("reopened"),
            () => HeadlessApp.Click(window, AppTexts.Quit),
        ]);
        // Loaded comes again when the window is shown again.
        if (script is not null)
            return;
        // The user quits only when the test says so. Until then the test may use the running bridge.
        var asked = Task.Run(Console.In.ReadLine);
        script = new DispatcherTimer(Pause, DispatcherPriority.Normal, (_, _) =>
        {
            if (steps.Count > 1 || asked.IsCompleted)
                steps.Dequeue()();
        });
        script.Start();

        void Report(string step) => Console.WriteLine($"{step} {(window.IsVisible ? "visible" : "hidden")}");
    }

    private static DispatcherTimer? script;
}
