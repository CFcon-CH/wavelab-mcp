using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WaveLab.Mcp.App.Clients;

/// <summary>What the user confirmed to have installed.</summary>
/// <param name="Name">Name in the list of Claude Desktop, with the random mark of this file.</param>
/// <param name="Sha256">Checksum of the whole file.</param>
internal sealed record DesktopProof(string Name, string Version, string Sha256, string Manifest);

/// <summary>
/// Claude Desktop. This program only prepares a file with an extension. The user installs and removes it there, because Claude
/// Desktop offers no way for another program to list, compare or remove extensions. Nothing of Claude Desktop is read or changed.
/// </summary>
/// <param name="claude">Claude Code. A local code session loads the servers of both, so only one of them may have WaveLab.</param>
internal sealed class ClaudeDesktopExtension(ClientPlace place, Client claude)
{
    public const string DisplayName = "Claude Desktop";
    public const string ListName = "WaveLab MCP";
    private const int MarkLength = 8;
    private const string ProofName = "claude-desktop";

    /// <summary>What was prepared last. It says nothing about an installation.</summary>
    private const string PreparedName = "claude-desktop-prepared";
    private const string ManifestName = "manifest.json";
    private const string TextName = "liesmich.txt";
    private static readonly SearchValues<char> MarkDigits = SearchValues.Create("0123456789ABCDEF");

    public string Package { get; } = Path.Combine(place.Data, "WaveLabMcpBridge.mcpb");

    public string Adapter => place.Adapter;

    /// <summary>True until the user has confirmed that the extension is gone.</summary>
    public bool LeavesFiles => File.Exists(Package) || place.HasProof(PreparedName) || place.HasProof(ProofName);

    /// <summary>Creates the file and opens it. Only if the user saw no WaveLab in Claude Desktop and Claude Code has none.</summary>
    public ClientResult Prepare(DesktopAnswer desktop)
    {
        if (ClientSetup.Stop(desktop) is { } stop)
            return stop;
        if (claude.Redirection is { } redirection)
            return redirection;
        if (new ClaudeSources(claude.Settings, place.Adapter).Look() is { } found)
            return new ClientResult(found.Taken ? ClientOutcome.Taken : ClientOutcome.Unreadable, found.Source);
        string name = $"{ListName} {RandomNumberGenerator.GetHexString(MarkLength)}";
        string version = typeof(ClaudeDesktopExtension).Assembly.GetName().Version!.ToString(3);
        string manifest = Manifest(name, version);
        byte[] package = Pack(manifest);
        try
        {
            // The user has just seen that an earlier extension is gone, so its proof must not speak for the new one.
            place.DeleteProof(ProofName);
            place.StoreProof(PreparedName, JsonSerializer.Serialize(new DesktopProof(name, version, Hash(package), manifest)));
            File.WriteAllBytes(Package, package);
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.FileFailed, Package);
        }
        try
        {
            place.Open(Package);
            return new ClientResult(ClientOutcome.Prepared, Package, Extension: name);
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.NotOpened, Package, Extension: name);
        }
    }

    /// <summary>The user says that the extension is installed. Only the file that was prepared here, byte for byte, gets a proof.</summary>
    public ClientResult ConfirmInstalled()
    {
        try
        {
            string text = place.ReadProof(PreparedName)!;
            var prepared = Parse(text);
            if (prepared.Sha256 != Hash(File.ReadAllBytes(Package)))
                return new ClientResult(ClientOutcome.NotConfirmed, Package);
            place.StoreProof(ProofName, text);
            return new ClientResult(ClientOutcome.Confirmed, Package, Extension: prepared.Name);
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.NotConfirmed, Package);
        }
    }

    /// <summary>What the user may remove in Claude Desktop, if its origin is proven.</summary>
    public ClientResult ShowOrigin()
    {
        try
        {
            if (place.ReadProof(ProofName) is not { } text)
                return new ClientResult(ClientOutcome.NoProof);
            var proof = Parse(text);
            return new ClientResult(ClientOutcome.Own, Package, Extension: $"{proof.Name}, Version {proof.Version}");
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.Changed);
        }
    }

    /// <summary>File and proof go only after the user has looked again and found no WaveLab.</summary>
    public ClientResult ConfirmRemoved(DesktopAnswer desktop)
    {
        if (desktop is DesktopAnswer.Present or DesktopAnswer.Unsure)
            return new ClientResult(ClientOutcome.StillThere);
        if (ClientSetup.Stop(desktop) is { } stop)
            return stop;
        try
        {
            if (File.Exists(Package))
                File.Delete(Package);
            place.DeleteProof(PreparedName);
            place.DeleteProof(ProofName);
            return new ClientResult(ClientOutcome.Removed);
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.FileFailed, Package);
        }
    }

    /// <summary>Starts what Claude Desktop would start, but only if that is the installed adapter.</summary>
    public async Task<ConnectionFinding> CheckAsync(TimeSpan limit)
    {
        try
        {
            if (JsonElement.Parse(ReadManifest()).GetProperty("server").GetProperty("mcp_config").GetProperty("command").GetString() != place.Adapter)
                return ConnectionFinding.NoExtension;
        }
        catch (Exception)
        {
            return ConnectionFinding.NoExtension;
        }
        return await ConnectionCheck.RunAsync(place.Adapter, limit).ConfigureAwait(false);
    }

    /// <summary>Throws unless every value is one that <see cref="Prepare"/> writes. The file itself is not needed.</summary>
    private static DesktopProof Parse(string text)
    {
        var proof = JsonSerializer.Deserialize<DesktopProof>(text, JsonSerializerOptions.Strict)!;
        var manifest = JsonElement.Parse(proof.Manifest);
        bool valid = proof.Name.StartsWith($"{ListName} ", StringComparison.Ordinal)
            && proof.Name.Length == ListName.Length + 1 + MarkLength
            && !proof.Name.AsSpan(ListName.Length + 1).ContainsAnyExcept(MarkDigits)
            && Version.TryParse(proof.Version, out _)
            && Convert.FromHexString(proof.Sha256).Length == SHA256.HashSizeInBytes
            && manifest.GetProperty("display_name").GetString() == proof.Name
            && manifest.GetProperty("version").GetString() == proof.Version;
        return valid ? proof : throw new FormatException();
    }

    private static string Hash(byte[] package) => Convert.ToHexString(SHA256.HashData(package));

    /// <summary>The adapter stays where it is installed, so an update of the bridge needs no new extension.</summary>
    private string Manifest(string name, string version) =>
        new JsonObject
        {
            ["manifest_version"] = "0.3",
            ["name"] = "wavelab-mcp-bridge",
            ["display_name"] = name,
            ["version"] = version,
            ["description"] = "Startet den Adapter der installierten WaveLab MCP Bridge. Kein Produkt von Steinberg.",
            ["author"] = new JsonObject { ["name"] = "CFcon" },
            ["server"] = new JsonObject
            {
                ["type"] = "binary",
                ["entry_point"] = TextName,
                ["mcp_config"] = new JsonObject { ["command"] = place.Adapter, ["args"] = new JsonArray() },
            },
            ["compatibility"] = new JsonObject { ["platforms"] = new JsonArray("win32") },
        }.ToJsonString();

    private static byte[] Pack(string manifest)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            Write(archive, ManifestName, manifest);
            Write(archive, TextName, "Diese Erweiterung enthält kein Programm. Sie startet den Adapter der installierten WaveLab MCP Bridge.");
        }
        return stream.ToArray();
    }

    private static void Write(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }

    private string ReadManifest()
    {
        using var archive = ZipFile.OpenRead(Package);
        using var reader = new StreamReader(archive.GetEntry(ManifestName)!.Open());
        return reader.ReadToEnd();
    }
}
