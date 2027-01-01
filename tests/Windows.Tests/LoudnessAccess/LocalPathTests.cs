using WaveLab.Mcp.Windows.LoudnessAccess;

namespace WaveLab.Mcp.Windows.Tests.LoudnessAccess;

public sealed class LocalPathTests
{
    [Theory]
    [InlineData(@"C:\Musik\Titel.wav")]
    [InlineData("c:/Musik/Titel.wav")]
    public void ADrivePathIsSplitIntoItsNames(string path)
    {
        LocalPath parsed = LocalPath.Parse(path)!;

        Assert.Equal("C:", parsed.Drive);
        Assert.Equal(["Musik", "Titel.wav"], parsed.Names);
    }

    [Theory]
    [InlineData("")]
    [InlineData("C:")]
    [InlineData(@"C:\")]
    [InlineData("Titel.wav")]
    [InlineData(@"C:Titel.wav")]
    [InlineData(@"\Musik\Titel.wav")]
    [InlineData(@"1:\Titel.wav")]
    [InlineData(@"CD\Titel.wav")]
    [InlineData(@"\\server\share\Titel.wav")]
    [InlineData("//server/share/Titel.wav")]
    [InlineData(@"\\?\C:\Titel.wav")]
    [InlineData(@"\\.\C:\Titel.wav")]
    [InlineData(@"\??\C:\Titel.wav")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"C:\Musik\..\Titel.wav")]
    [InlineData(@"C:\Musik\.\Titel.wav")]
    [InlineData(@"C:\Musik\\Titel.wav")]
    [InlineData(@"C:\Musik\")]
    [InlineData(@"C:\Titel.wav.")]
    [InlineData(@"C:\Titel.wav ")]
    [InlineData(@"C:\Titel.wav:stream")]
    [InlineData(@"C:\Titel.wav::$DATA")]
    [InlineData(@"C:\Musik:$I30:$INDEX_ALLOCATION\Titel.wav")]
    [InlineData(@"C:\*.wav")]
    [InlineData(@"C:\Tite?.wav")]
    [InlineData("C:\\Titel\0.wav")]
    [InlineData("C:\\Titel\u001f.wav")]
    public void EverythingElseIsRefused(string path) => Assert.Null(LocalPath.Parse(path));

    [Fact]
    public void ANameHasAtMost255Characters()
    {
        Assert.NotNull(LocalPath.Parse(@"C:\" + new string('x', 255)));
        Assert.Null(LocalPath.Parse(@"C:\" + new string('x', 256)));
    }

    [Theory]
    [InlineData(@"C:\Musik\Titel.wav", new[] { "Titel.wav" })]
    [InlineData(@"c:\mUSIK\Album\Titel.wav", new[] { "Album", "Titel.wav" })]
    [InlineData(@"C:\Musik", null)]
    [InlineData(@"C:\Musik2\Titel.wav", null)]
    [InlineData(@"C:\Musi\Titel.wav", null)]
    [InlineData(@"C:\Titel.wav", null)]
    [InlineData(@"D:\Musik\Titel.wav", null)]
    public void OnlyWhatIsBelowTheFolderIsInside(string path, string[]? names) =>
        Assert.Equal(names, LocalPath.Parse(path)!.Below(LocalPath.Parse(@"C:\Musik")!));
}
