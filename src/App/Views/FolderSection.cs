using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Views;

/// <summary>Shows the folder for measuring and changes it. Nothing else in the program leads to a change.</summary>
internal sealed class FolderSection : StackPanel
{
    private readonly FolderChoice folders;
    private readonly Func<Task<string?>> pick;
    private readonly TextBlock state = Look.Label();
    private readonly TextBlock note = Look.Label(brush: Look.BrushOf(Tone.Blocked));
    private readonly Button turnOff = new() { Content = FolderTexts.TurnOff };

    /// <param name="pick">Asks the user for a folder. Null if the user gave up.</param>
    public FolderSection(FolderChoice folders, Func<Task<string?>> pick)
    {
        (this.folders, this.pick) = (folders, pick);
        Spacing = 6;
        var choose = new Button { Content = FolderTexts.Choose };
        choose.Click += OnChoose;
        turnOff.Click += OnTurnOff;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        buttons.Children.AddRange([choose, turnOff]);
        Children.AddRange([Look.Title(FolderTexts.Title), state, buttons, note, Look.Label(FolderTexts.Scope, 12.5, Look.Muted)]);
        Update(null);
    }

    /// <summary>Null if nothing was picked.</summary>
    internal static string? PathOf(IEnumerable<IStorageItem> picked) => picked.Select(item => item.TryGetLocalPath()).FirstOrDefault();

    private async void OnChoose(object? sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        string? refusal = null;
        if (await pick() is { } path && await Task.Run(() => folders.Choose(path)) is { } failure)
            refusal = FolderTexts.Describe(failure);
        Update(refusal);
    }

    private async void OnTurnOff(object? sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        await Task.Run(folders.TurnOff);
        Update(null);
    }

    private void Update(string? refusal)
    {
        bool unusable = folders.HasUnusableStore;
        // After a failed deletion the note says what is stored.
        string off = unusable && !folders.IsUnsaved ? FolderTexts.UnusableStore : FolderTexts.Off;
        state.Text = folders.Current is { } current ? FolderTexts.On(current.Path) : off;
        // An unusable choice can be deleted as well, and a failed deletion can be repeated. Otherwise it could count again one day.
        turnOff.IsEnabled = unusable || folders.Current is not null;
        note.Text = refusal ?? (folders.IsUnsaved ? FolderTexts.Unsaved : null);
        note.IsVisible = note.Text is not null;
        IsEnabled = true;
    }
}
