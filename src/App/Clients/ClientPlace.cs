using System.Diagnostics;
using System.Globalization;

namespace WaveLab.Mcp.App.Clients;

/// <summary>Where clients and proofs are. Tests use folders and commands of their own.</summary>
/// <param name="Home">Folder of the user. The settings of the clients are below it.</param>
/// <param name="Data">Folder of this program for the proofs of origin.</param>
/// <param name="Adapter">The program that the clients start.</param>
internal sealed record ClientPlace(string Home, string Data, string Adapter)
{
    public Func<string, string?> Find { get; init; } = name => ClientCommand.Find(name, Environment.GetEnvironmentVariable("PATH"));
    public Func<CommandCall, Task<CommandResult?>> RunAsync { get; init; } = ClientCommand.RunAsync;
    public Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    /// <summary>Opens a file with the program that Windows has for it.</summary>
    public Action<string> Open { get; init; } = file => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    public static ClientPlace ForThisComputer() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CFcon", "WaveLabMcpClients"),
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Adapter.exe" : "Adapter"));

    /// <summary>Text of the entry as it was right after this program had it added.</summary>
    public string? ReadProof(string client) => File.Exists(ProofFile(client)) ? File.ReadAllText(ProofFile(client)) : null;

    public void StoreProof(string client, string entry)
    {
        Directory.CreateDirectory(Data);
        File.WriteAllText(ProofFile(client), entry);
    }

    public bool HasProof(string client) => File.Exists(ProofFile(client));

    public void DeleteProof(string client)
    {
        if (HasProof(client))
            File.Delete(ProofFile(client));
    }

    /// <summary>The copy stays next to the original, because both may contain secrets. An earlier copy is never replaced. Null if there is no original.</summary>
    public string? BackUp(string file)
    {
        if (!File.Exists(file))
            return null;
        string name = string.Create(CultureInfo.InvariantCulture, $"{file}.wavelab-mcp-{Clock.GetLocalNow():yyyyMMdd-HHmmss-fff}");
        string copy = $"{name}.bak";
        int number = 1;
        while (File.Exists(copy))
            copy = $"{name}-{++number}.bak";
        File.Copy(file, copy);
        return copy;
    }

    private string ProofFile(string client) => Path.Combine(Data, $"{client}.txt");
}
