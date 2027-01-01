using System.Diagnostics;
using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

/// <summary>Real processes, but no client: the .NET host and a small script stand in for one.</summary>
public sealed class ClientCommandTests : IDisposable
{
    private static readonly string Dotnet = ClientCommand.Find("dotnet", Environment.GetEnvironmentVariable("PATH"))!;
    private readonly string folder = Directory.CreateTempSubdirectory("wavelab p1 ä ").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void OnlyTheSearchPathCounts()
    {
        string file = Path.Combine(folder, OperatingSystem.IsWindows() ? "client.cmd" : "client");
        File.WriteAllText(file, "");

        Assert.Null(ClientCommand.Find("client", null));
        Assert.Null(ClientCommand.Find("client", "relative"));
        Assert.Equal(file, ClientCommand.Find("client", string.Join(Path.PathSeparator, "", Path.Combine(folder, "missing"), folder)));
        if (!OperatingSystem.IsWindows())
            return;
        string program = Path.ChangeExtension(file, ".exe");
        File.WriteAllText(program, "");
        Assert.Equal(program, ClientCommand.Find("client", folder));
    }

    [Fact]
    public async Task ReturnsTheExitCodeAndOnlyTheStandardOutput()
    {
        var version = await ClientCommand.RunAsync(new CommandCall(Dotnet, folder, null, "--version"));
        Assert.Equal((0, true), (version!.ExitCode, Version.TryParse(version.Output.Trim().Split('-')[0], out _)));

        var failed = await ClientCommand.RunAsync(new CommandCall(Dotnet, folder, null, "exec", "missing.dll"));
        Assert.NotEqual(0, failed!.ExitCode);
    }

    /// <summary>The command of a client may be a script. Spaces and umlauts stand in the folder and in the argument.</summary>
    [Fact]
    public async Task AScriptGetsItsArgumentsAndTheFolderForTheCopy()
    {
        string file = Path.Combine(folder, OperatingSystem.IsWindows() ? "client.cmd" : "client");
        await File.WriteAllTextAsync(file, OperatingSystem.IsWindows() ? "@chcp 65001 >nul\r\n@echo %~2^|%CODEX_HOME%\r\n" : "#!/bin/sh\necho \"$2|$CODEX_HOME\"\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var result = await ClientCommand.RunAsync(new CommandCall(file, folder, folder, "add", ClientFixture.Adapter));

        Assert.Equal($"{ClientFixture.Adapter}|{folder}", result!.Output.Trim());
    }

    [Fact]
    public async Task ACommandThatDoesNotEndIsStopped()
    {
        var waited = Stopwatch.StartNew();
        var call = OperatingSystem.IsWindows()
            ? new CommandCall(Path.Combine(Environment.SystemDirectory, "ping.exe"), folder, null, "-n", "60", "127.0.0.1")
            : new CommandCall("/bin/sleep", folder, null, "60");

        Assert.Null(await ClientCommand.RunAsync(call, TimeSpan.FromSeconds(1)));

        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30));
    }
}
