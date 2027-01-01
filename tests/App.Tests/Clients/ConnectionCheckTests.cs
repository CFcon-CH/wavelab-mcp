using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

/// <summary>The case with a running bridge is part of <see cref="ProgramTests"/>, because it needs the real program.</summary>
public sealed class ConnectionCheckTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("wavelab p1 ä ").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    /// <summary>Like an installation: the program itself, in a folder with a space and an umlaut.</summary>
    [Fact]
    public async Task AnAdapterWithoutABridgeIsNamed()
    {
        string adapter = Path.GetFileName(ClientPlace.ForThisComputer().Adapter);
        foreach (string file in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll")
            .Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "Adapter*")).Distinct())
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

        Assert.Equal(ConnectionFinding.NoBridge, await ConnectionCheck.RunAsync(Path.Combine(folder, adapter), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task AMissingAdapterIsNamed() =>
        Assert.Equal(ConnectionFinding.NoAdapter, await ConnectionCheck.RunAsync(Path.Combine(folder, "missing"), TimeSpan.FromSeconds(10)));
}
