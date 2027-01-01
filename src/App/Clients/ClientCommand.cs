using System.Diagnostics;
using System.Text;

namespace WaveLab.Mcp.App.Clients;

/// <param name="Output">Standard output only.</param>
internal sealed record CommandResult(int ExitCode, string Output);

/// <param name="File">Full path of the command.</param>
/// <param name="Folder">Working folder.</param>
/// <param name="CodexHome">Null: the command uses the settings of the user.</param>
internal sealed record CommandCall(string File, string Folder, string? CodexHome, params string[] Arguments);

/// <summary>Finds and runs the command line program of a client.</summary>
internal static class ClientCommand
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>Only the folders of the search path count. Any other place would be a guess.</summary>
    public static string? Find(string name, string? searchPath)
    {
        string[] endings = OperatingSystem.IsWindows() ? [".exe", ".cmd"] : [""];
        return (searchPath ?? "").Split(Path.PathSeparator)
            .Where(folder => Path.IsPathFullyQualified(folder))
            .SelectMany(folder => endings.Select(ending => Path.Combine(folder, name + ending)))
            .FirstOrDefault(File.Exists);
    }

    public static Task<CommandResult?> RunAsync(CommandCall call) => RunAsync(call, Limit);

    /// <summary>Null if the command did not end in time. It is stopped then, together with everything it has started.</summary>
    internal static async Task<CommandResult?> RunAsync(CommandCall call, TimeSpan limit)
    {
        var start = new ProcessStartInfo(call.File, call.Arguments)
        {
            WorkingDirectory = call.Folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (call.CodexHome is not null)
            start.Environment["CODEX_HOME"] = call.CodexHome;
        using var process = Process.Start(start)!;
        using var stop = new CancellationTokenSource(limit);
        try
        {
            // A question of the command finds no answer, so it cannot wait for one.
            process.StandardInput.Close();
            string[] texts = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(CancellationToken.None),
                process.StandardError.ReadToEndAsync(CancellationToken.None)).WaitAsync(stop.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(stop.Token).ConfigureAwait(false);
            return new CommandResult(process.ExitCode, texts[0]);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return null;
        }
    }
}
