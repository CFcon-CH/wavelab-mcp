using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace WaveLab.Mcp.App.Tests;

/// <summary>One user interface thread for all tests of this assembly, without a screen.</summary>
internal static class HeadlessApp
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    public static AppBuilder BuildAvaloniaApp() => UseHeadless(AppBuilder.Configure(() => new BridgeApp(new FakeBridgeHost())));

    public static AppBuilder UseHeadless(AppBuilder builder) => builder.UseHeadless(new AvaloniaHeadlessPlatformOptions());

    public static Task RunAsync(Action test) => Session.Value.Dispatch(test, CancellationToken.None);

    public static Task RunAsync(Func<Task> test) => Session.Value.Dispatch<int>(async () =>
    {
        await test();
        return 0;
    }, CancellationToken.None);

    public static Button ButtonOf(Window window, string text) =>
        window.GetLogicalDescendants().OfType<Button>().Single(button => Equals(button.Content, text));

    public static void Click(Window window, string text) => ButtonOf(window, text).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>All texts a user can see, in the order of the window.</summary>
    public static string[] TextsOf(Window window) =>
        [.. window.GetLogicalDescendants().OfType<TextBlock>().Where(text => text.IsEffectivelyVisible).Select(text => text.Text ?? "")];
}
