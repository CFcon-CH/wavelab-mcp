using System.Text.Json;

namespace WaveLab.Mcp.App.Clients;

/// <summary>
/// Codex. Its command replaces an entry of the same name without asking and removes more than the visible entry. So the name must
/// be free in its own list first, and every removal is tried on a copy before.
/// </summary>
internal sealed class CodexClient(ClientPlace place) : Client(place, "codex", HomeVariable)
{
    private const string HomeVariable = "CODEX_HOME";
    private const string FileName = "config.toml";

    public override string DisplayName => "Codex";

    public override string Settings { get; } = Path.Combine(place.Home, ".codex", FileName);

    protected override string[] AddArguments => ["mcp", "add", Entry, "--", Place.Adapter];

    protected override string[] RemoveArguments => ["mcp", "remove", Entry];

    protected override async Task<ClientResult> AddAsync(string command)
    {
        if ((await ListAsync(command).ConfigureAwait(false)).ContainsKey(Entry))
            return Result(ClientOutcome.Taken);
        string before = ReadSettings();
        await ChangeAsync(command, AddArguments).ConfigureAwait(false);
        string added = Surplus(ReadSettings(), before);
        if (added.Length == 0)
            return Result(ClientOutcome.Refused);
        var servers = await ListAsync(command).ConfigureAwait(false);
        if (servers.GetValueOrDefault(Entry) != Place.Adapter)
            return Result(ClientOutcome.Unclear);
        StoreProof(added);
        return Result(ClientOutcome.Added);
    }

    protected override async Task<ClientResult> RemoveAsync(string command, string proof)
    {
        string before = ReadSettings();
        string removal = await TryOnCopyAsync(command, before).ConfigureAwait(false);
        if (removal.Length == 0)
            return Finish(ClientOutcome.Gone);
        if (removal != proof || ReadSettings() != before)
            return Result(ClientOutcome.Changed);
        await ChangeAsync(command, RemoveArguments).ConfigureAwait(false);
        string removed = Surplus(before, ReadSettings());
        if (removed.Length == 0)
            return Result(ClientOutcome.Refused);
        return removed == proof ? Finish(ClientOutcome.Removed) : Result(ClientOutcome.Unclear);
    }

    /// <summary>
    /// The lines that <paramref name="larger"/> has in addition, sorted. Empty lines and the kind of line ends do not count.
    /// </summary>
    /// <exception cref="InvalidDataException"><paramref name="smaller"/> has a line of its own.</exception>
    internal static string Surplus(string larger, string smaller)
    {
        var rest = LinesOf(larger);
        if (!LinesOf(smaller).All(rest.Remove))
            throw new InvalidDataException("The settings have changed in another way.");
        rest.Sort(StringComparer.Ordinal);
        return string.Join('\n', rest);
    }

    private static List<string> LinesOf(string text) => [.. text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length != 0)];

    private string ReadSettings() => File.Exists(Settings) ? File.ReadAllText(Settings) : "";

    /// <summary>Name and command of every server. An error is never an empty list.</summary>
    private async Task<Dictionary<string, string?>> ListAsync(string command)
    {
        var result = await Place.RunAsync(new CommandCall(command, Place.Home, null, "mcp", "list", "--json")).ConfigureAwait(false);
        if (result is not { ExitCode: 0 })
            throw new InvalidDataException("Codex cannot read its settings.");
        return JsonElement.Parse(result.Output).EnumerateArray().ToDictionary(
            server => server.GetProperty("name").GetString()!,
            server => server.GetProperty("transport").TryGetProperty("command", out var start) ? start.GetString() : null,
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Lets Codex remove the entry from a copy and returns the lines that went with it.</summary>
    private async Task<string> TryOnCopyAsync(string command, string settings)
    {
        string folder = Path.Combine(Path.GetDirectoryName(Settings)!, $"wavelab-mcp-{Guid.NewGuid():N}");
        Copy = folder;
        CommandResult? result;
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, FileName), settings).ConfigureAwait(false);
            result = await Place.RunAsync(new CommandCall(command, folder, folder, RemoveArguments)).ConfigureAwait(false);
            if (result is not { ExitCode: 0 })
                throw new InvalidDataException("Codex cannot remove the entry from the copy.");
            return Surplus(settings, await File.ReadAllTextAsync(Path.Combine(folder, FileName)).ConfigureAwait(false));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
            Copy = null;
        }
    }
}
