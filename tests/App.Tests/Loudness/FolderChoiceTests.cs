using WaveLab.Mcp.App.Loudness;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.App.Tests.Loudness;

public sealed class FolderChoiceTests : IDisposable
{
    private readonly FolderFixture fixture = new();

    public void Dispose() => fixture.Dispose();

    [Fact]
    public void WithoutAChoiceMeasuringIsOff()
    {
        AssertOff(fixture.Start(), unusableStore: false);
        Assert.EndsWith(Path.Combine("CFcon", "WaveLabMcpMeasuring", "folder.txt"), FolderChoice.FileForThisUser, StringComparison.Ordinal);
    }

    [Fact]
    public void AChoiceCountsAtOnceAndAtTheNextStart()
    {
        var folders = fixture.Start();

        Assert.Null(folders.Choose(FolderFixture.Music));

        AssertOn(FolderFixture.Music, folders);
        Assert.False(folders.IsUnsaved);
        AssertOn(FolderFixture.Music, fixture.Start());
    }

    [Fact]
    public void AnotherChoiceCancelsTheFirstBeforeTheNewOneIsKnown()
    {
        var folders = fixture.Start();
        folders.Choose(FolderFixture.Music);
        var first = TokenOf(folders);
        List<(string?, bool)> seen = [];
        using var watch = first.Register(() => seen.Add((folders.Current?.Path, TokenOf(folders).IsCancellationRequested)));

        folders.Choose(FolderFixture.Voices);

        Assert.Equal([(FolderFixture.Music, true)], seen);
        Assert.True(first.IsCancellationRequested);
        AssertOn(FolderFixture.Voices, folders);
        AssertOn(FolderFixture.Voices, fixture.Start());
    }

    [Theory]
    [InlineData(FolderChoiceFailure.Network)]
    [InlineData(FolderChoiceFailure.WholeDrive)]
    [InlineData(FolderChoiceFailure.Unusable)]
    public void ARefusalChangesNothing(FolderChoiceFailure failure)
    {
        var folders = fixture.Start();
        folders.Choose(FolderFixture.Music);
        var selection = TokenOf(folders);
        fixture.Refusal = failure;

        Assert.Equal(failure, folders.Choose(FolderFixture.Voices));

        Assert.Equal(selection, TokenOf(folders));
        AssertOn(FolderFixture.Music, folders);
        fixture.Refusal = null;
        AssertOn(FolderFixture.Music, fixture.Start());
    }

    [Fact]
    public void TurningOffCancelsAtOnceAndStaysOffAfterARestart()
    {
        var folders = fixture.Start();
        folders.Choose(FolderFixture.Music);
        var selection = TokenOf(folders);

        folders.TurnOff();
        folders.TurnOff();

        Assert.True(selection.IsCancellationRequested);
        Assert.False(folders.IsUnsaved);
        AssertOff(folders, unusableStore: false);
        AssertOff(fixture.Start(), unusableStore: false);
        folders.Choose(FolderFixture.Voices);
        AssertOn(FolderFixture.Voices, folders);
    }

    [Fact]
    public void AnotherOrAMissingFolderIsNotTakenOver()
    {
        fixture.Start().Choose(FolderFixture.Music);

        fixture.Identity = "another";
        AssertOff(fixture.Start(), unusableStore: true);
        fixture.Refusal = FolderChoiceFailure.Unusable;
        var folders = fixture.Start();
        AssertOff(folders, unusableStore: true);

        // For example a drive that is connected again.
        (fixture.Refusal, fixture.Identity) = (null, FolderFixture.Number);
        AssertOn(FolderFixture.Music, fixture.Start());
        folders.TurnOff();
        AssertOff(fixture.Start(), unusableStore: false);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0\u0001\u0002")]
    [InlineData(FolderFixture.Music)]
    [InlineData(FolderFixture.Music + "\n" + FolderFixture.Number + "\nmore")]
    public void ADamagedStoreMeansOff(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.Store)!);
        File.WriteAllText(fixture.Store, content);

        AssertOff(fixture.Start(), unusableStore: true);
    }

    /// <summary>A folder takes the place of the file, so it can neither be read nor written.</summary>
    [Fact]
    public void AnUnreadableStoreMeansOffAndAFailedSaveIsNoticed()
    {
        Directory.CreateDirectory(fixture.Store);
        var folders = fixture.Start();
        AssertOff(folders, unusableStore: true);

        Assert.Null(folders.Choose(FolderFixture.Music));

        Assert.True(folders.IsUnsaved);
        AssertOn(FolderFixture.Music, folders);
        AssertOff(fixture.Start(), unusableStore: true);
        Directory.Delete(fixture.Store);
        folders.Choose(FolderFixture.Music);
        Assert.False(folders.IsUnsaved);
    }

    /// <summary>The stored choice survives, so the window has to say it and the deletion can be repeated.</summary>
    [Fact]
    public void AFailedDeletionIsNoticedBecauseTheChoiceCountsAgainLater()
    {
        var folders = fixture.Start();
        folders.Choose(FolderFixture.Music);
        var selection = TokenOf(folders);
        fixture.DenyAccess();

        folders.TurnOff();

        Assert.True(selection.IsCancellationRequested);
        Assert.True(folders.IsUnsaved);
        AssertOff(folders, unusableStore: true);
        AssertOff(fixture.Start(), unusableStore: true);

        fixture.AllowAccess();
        AssertOn(FolderFixture.Music, fixture.Start());
        folders.TurnOff();
        Assert.False(folders.IsUnsaved);
        AssertOff(folders, unusableStore: false);
        AssertOff(fixture.Start(), unusableStore: false);
    }

    [Fact]
    public void TurningOffWithoutTheFolderOfTheStoreIsNoFailure()
    {
        var folders = fixture.Start();
        folders.Choose(FolderFixture.Music);
        Directory.Delete(Path.GetDirectoryName(fixture.Store)!, recursive: true);

        folders.TurnOff();

        Assert.False(folders.IsUnsaved);
        AssertOff(folders, unusableStore: false);
    }

    [Fact]
    public void AFailedSaveBelowAFileIsNoticedToo()
    {
        File.WriteAllText(Path.GetDirectoryName(fixture.Store)!, "");
        var folders = fixture.Start();

        folders.Choose(FolderFixture.Music);

        Assert.True(folders.IsUnsaved);
        AssertOn(FolderFixture.Music, folders);
    }

    private static CancellationToken TokenOf(IMeasurementSwitch control) => control.Selection;

    private static void AssertOn(string path, FolderChoice folders)
    {
        Assert.Equal(path, folders.Current?.Path);
        Assert.False(TokenOf(folders).IsCancellationRequested);
        Assert.False(folders.HasUnusableStore);
    }

    private static void AssertOff(FolderChoice folders, bool unusableStore)
    {
        Assert.Null(folders.Current);
        Assert.True(TokenOf(folders).IsCancellationRequested);
        Assert.Equal(unusableStore, folders.HasUnusableStore);
    }
}

/// <summary>A store of its own and a check that accepts every folder unless told otherwise.</summary>
internal sealed class FolderFixture : IDisposable
{
    public const string Music = @"D:\Musik\Master";
    public const string Voices = @"D:\Sprache";
    public const string Number = "0A1B";
    private readonly string root = Directory.CreateTempSubdirectory("wavelab-l2b-").FullName;

    public string Store => Path.Combine(root, "data", "folder.txt");

    public FolderChoiceFailure? Refusal { get; set; }

    public string Identity { get; set; } = Number;

    public FolderChoice Start() => new(Store, path => Refusal is null ? (new ChosenFolder(path, Identity), null) : (null, Refusal));

    /// <summary>
    /// A folder takes the place of the stored file. Every access to it is denied, on all systems and for every user,
    /// and <see cref="File.Exists"/> says false as it does without access to the profile.
    /// </summary>
    public void DenyAccess()
    {
        File.Move(Store, Store + ".kept");
        Directory.CreateDirectory(Store);
    }

    public void AllowAccess()
    {
        Directory.Delete(Store);
        File.Move(Store + ".kept", Store);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
