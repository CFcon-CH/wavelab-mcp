using System.Text.Json;

namespace WaveLab.Mcp.App.Clients;

/// <param name="Source">The file in question.</param>
/// <param name="Taken">False: the file could not be read for certain.</param>
internal sealed record SourceFinding(string Source, bool Taken);

/// <summary>
/// Every place where Claude Code may already have WaveLab: for the user, per project and in the project file of each known
/// project. Projects that Claude Code does not know yet are not checked.
/// </summary>
internal sealed class ClaudeSources(string settings, string adapter)
{
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>The first source that is taken or unclear. Null: WaveLab is in none of them.</summary>
    public SourceFinding? Look()
    {
        var folders = new List<string>();
        return Ask(settings, () => SettingsHold(folders))
            ?? folders.Select(folder => Ask(Path.Combine(folder, ".mcp.json"), () => ProjectFileHolds(folder))).FirstOrDefault(found => found is not null);
    }

    /// <summary>Null if the file does not exist. Everything that is not plain JSON without repeated names is an error.</summary>
    internal static JsonElement? Read(string file)
    {
        try
        {
            return JsonElement.Parse(File.ReadAllText(file), Strict);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static bool Starts(JsonElement entry, string adapter) => entry.TryGetProperty("command", out var command)
        && string.Equals(Plain(command.GetString()), Plain(adapter), StringComparison.OrdinalIgnoreCase);

    /// <summary>A source that cannot be read, or that looks different than expected, never counts as free.</summary>
    private static SourceFinding? Ask(string source, Func<bool> holds)
    {
        try
        {
            return holds() ? new SourceFinding(source, true) : null;
        }
        catch (Exception)
        {
            return new SourceFinding(source, false);
        }
    }

    /// <param name="folders">Gets the folder of every known project.</param>
    private bool SettingsHold(List<string> folders)
    {
        if (Read(settings) is not { } user)
            return false;
        JsonProperty[] projects = user.TryGetProperty("projects", out var known) ? [.. known.EnumerateObject()] : [];
        folders.AddRange(projects.Select(project => project.Name));
        return Holds(user) || projects.Any(project => Holds(project.Value));
    }

    private bool ProjectFileHolds(string folder)
    {
        // A drive that is not there says nothing about the file on it.
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(Path.GetPathRoot(folder)))
            throw new IOException("The folder of this project cannot be reached.");
        return Read(Path.Combine(folder, ".mcp.json")) is { } project && Holds(project);
    }

    private bool Holds(JsonElement section) => section.TryGetProperty("mcpServers", out var servers)
        && servers.EnumerateObject().Any(IsWaveLab);

    private bool IsWaveLab(JsonProperty server) =>
        server.Name.Equals(Client.Entry, StringComparison.OrdinalIgnoreCase) || Starts(server.Value, adapter);

    private static string? Plain(string? path) => path?.Replace('\\', '/');
}
