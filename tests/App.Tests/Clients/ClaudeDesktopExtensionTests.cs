using System.ComponentModel;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using WaveLab.Mcp.App.Clients;
using WaveLab.Mcp.App.Texts;

namespace WaveLab.Mcp.App.Tests.Clients;

public sealed class ClaudeDesktopExtensionTests : IDisposable
{
    private const string Proof = "claude-desktop";
    private readonly ClientFixture fixture = new();
    private readonly ClaudeDesktopExtension desktop;

    public ClaudeDesktopExtensionTests() => desktop = new ClientSetup(fixture.Place).Desktop;

    public void Dispose() => fixture.Dispose();

    [Fact]
    public async Task TheFileHoldsOnlyTheCommandOfTheInstalledAdapter()
    {
        var result = desktop.Prepare(DesktopAnswer.Absent);

        Assert.Equal(new ClientResult(ClientOutcome.Prepared, desktop.Package, Extension: result.Extension), result);
        Assert.Matches("^WaveLab MCP [0-9A-F]{8}$", result.Extension);
        Assert.Equal([desktop.Package], fixture.Opened);
        await using var archive = await ZipFile.OpenReadAsync(desktop.Package);
        Assert.Equal(["manifest.json", "liesmich.txt"], archive.Entries.Select(entry => entry.FullName));
        var manifest = await JsonNode.ParseAsync(await archive.Entries[0].OpenAsync());
        string version = typeof(ClaudeDesktopExtension).Assembly.GetName().Version!.ToString(3);
        // The same content passed the check of the vendor's tool (mcpb 2.1.2).
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse($$"""
            {
              "manifest_version": "0.3",
              "name": "wavelab-mcp-bridge",
              "display_name": "{{result.Extension}}",
              "version": "{{version}}",
              "description": "Startet den Adapter der installierten WaveLab MCP Bridge. Kein Produkt von Steinberg.",
              "author": { "name": "CFcon" },
              "server": {
                "type": "binary",
                "entry_point": "liesmich.txt",
                "mcp_config": { "command": {{JsonSerializer.Serialize(ClientFixture.Adapter)}}, "args": [] }
              },
              "compatibility": { "platforms": ["win32"] }
            }
            """), manifest), manifest!.ToJsonString());
        Assert.Empty(fixture.Calls);
    }

    [Theory]
    [InlineData(nameof(DesktopAnswer.NotAnswered), nameof(ClientOutcome.DesktopNotAnswered))]
    [InlineData(nameof(DesktopAnswer.Present), nameof(ClientOutcome.DesktopTaken))]
    [InlineData(nameof(DesktopAnswer.Unsure), nameof(ClientOutcome.DesktopUnsure))]
    public void WithoutASureLookNothingIsPrepared(string answer, string expected) =>
        AssertNothingPrepared(new ClientResult(Enum.Parse<ClientOutcome>(expected)), Enum.Parse<DesktopAnswer>(answer));

    [Theory]
    [InlineData("""{"mcpServers":{"WaveLab":{}}}""", nameof(ClientOutcome.Taken))]
    [InlineData("""{"projects":{"/p":{"mcpServers":{"wavelab":{}}}}}""", nameof(ClientOutcome.Taken))]
    [InlineData("""{"mcpServers":""", nameof(ClientOutcome.Unreadable))]
    public void AnEntryOrAnUnclearFileAtClaudeCodeStops(string settings, string expected)
    {
        File.WriteAllText(fixture.ClaudeSettings, settings);

        AssertNothingPrepared(new ClientResult(Enum.Parse<ClientOutcome>(expected), fixture.ClaudeSettings));

        fixture.AssertUntouched(fixture.ClaudeSettings, settings);
    }

    [Fact]
    public void MovedSettingsOfClaudeCodeStop()
    {
        fixture.Variables["CLAUDE_CONFIG_DIR"] = "elsewhere";

        AssertNothingPrepared(new ClientResult(ClientOutcome.Redirected, "CLAUDE_CONFIG_DIR"));
    }

    [Fact]
    public void IfWindowsDoesNotOpenTheFileItIsStillReady()
    {
        fixture.Opening = _ => throw new Win32Exception();

        var result = desktop.Prepare(DesktopAnswer.Absent);

        Assert.Equal(ClientOutcome.NotOpened, result.Outcome);
        Assert.EndsWith($"diese Datei installieren: {desktop.Package}", ClientTexts.DescribeDesktop(result), StringComparison.Ordinal);
        Assert.Equal(result.Extension, desktop.ConfirmInstalled().Extension);
    }

    [Fact]
    public void AFileThatCannotBeWrittenIsNotOpened()
    {
        File.WriteAllText(fixture.Place.Data, "");

        Assert.Equal(new ClientResult(ClientOutcome.FileFailed, desktop.Package), desktop.Prepare(DesktopAnswer.Absent));

        Assert.Empty(fixture.Opened);
    }

    [Fact]
    public void TheProofComesOnlyAfterTheInstallationIsConfirmed()
    {
        string name = desktop.Prepare(DesktopAnswer.Absent).Extension!;
        Assert.Null(fixture.Place.ReadProof(Proof));
        var unproven = desktop.ShowOrigin();
        Assert.Equal(new ClientResult(ClientOutcome.NoProof), unproven);
        Assert.EndsWith("Sie können die Erweiterung in Claude Desktop unter „Extensions“ selbst entfernen.", ClientTexts.DescribeDesktop(unproven), StringComparison.Ordinal);

        Assert.Equal(new ClientResult(ClientOutcome.Confirmed, desktop.Package, Extension: name), desktop.ConfirmInstalled());

        var proof = JsonSerializer.Deserialize<DesktopProof>(fixture.Place.ReadProof(Proof)!)!;
        Assert.Equal((name, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(desktop.Package)))), (proof.Name, proof.Sha256));
        Assert.Contains(name, proof.Manifest, StringComparison.Ordinal);
        string text = ClientTexts.DescribeDesktop(desktop.ShowOrigin());
        Assert.Contains($"„{name}, Version {proof.Version}“", text, StringComparison.Ordinal);
        Assert.Contains("genügt genau ein Eintrag „WaveLab MCP“", text, StringComparison.Ordinal);
        Assert.Contains("Erteilte Freigaben für Werkzeuge können dabei verloren gehen.", text, StringComparison.Ordinal);
    }

    /// <summary>The proof of an earlier extension must not speak for a new one.</summary>
    [Fact]
    public void ANewExtensionNeedsANewConfirmation()
    {
        string first = desktop.Prepare(DesktopAnswer.Absent).Extension!;
        desktop.ConfirmInstalled();

        Assert.NotEqual(first, desktop.Prepare(DesktopAnswer.Absent).Extension);

        Assert.Equal(ClientOutcome.NoProof, desktop.ShowOrigin().Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no archive")]
    public void WithoutAReadableFileThereIsNothingToConfirm(string? content)
    {
        Directory.CreateDirectory(fixture.Place.Data);
        if (content is not null)
            File.WriteAllText(desktop.Package, content);

        AssertNotConfirmed();
    }

    /// <summary>Also a complete manifest with the right name is not the prepared file.</summary>
    [Theory]
    [InlineData("WaveLab MCP 00000000")]
    [InlineData(null)]
    public void AReplacedFileGetsNoProof(string? otherName)
    {
        string name = desktop.Prepare(DesktopAnswer.Absent).Extension!;
        ReplaceManifest(manifest => otherName is null ? $"{manifest} " : manifest.Replace(name, otherName, StringComparison.Ordinal));

        AssertNotConfirmed();
    }

    [Fact]
    public void ADeletedFileGetsNoProof()
    {
        desktop.Prepare(DesktopAnswer.Absent);
        File.Delete(desktop.Package);

        AssertNotConfirmed();
        Assert.True(desktop.LeavesFiles);
    }

    /// <summary>The bridge may be restarted while the user installs the extension.</summary>
    [Fact]
    public void ThePreparedFileIsStillKnownAfterARestart()
    {
        string name = desktop.Prepare(DesktopAnswer.Absent).Extension!;

        Assert.Equal(name, new ClientSetup(fixture.Place).Desktop.ConfirmInstalled().Extension);
    }

    /// <summary>The other command is a real adapter, so a start would find it.</summary>
    [Fact]
    public async Task TheCheckStartsOnlyTheInstalledAdapter()
    {
        desktop.Prepare(DesktopAnswer.Absent);
        ReplaceManifest(text =>
        {
            var manifest = JsonNode.Parse(text)!;
            manifest["server"]!["mcp_config"]!["command"] = ClientPlace.ForThisComputer().Adapter;
            return manifest.ToJsonString();
        });

        Assert.Equal(ConnectionFinding.NoExtension, await desktop.CheckAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Name":null,"Version":"1","Sha256":"1","Manifest":"1"}""")]
    [InlineData("""{"Name":"","Version":"","Sha256":"","Manifest":""}""")]
    public void AProofThatCannotBeReadIsUnclear(string proof) => AssertUnclear(proof);

    /// <summary>Each case spoils one value of a valid proof. The manifest follows where it can, so that only this value is wrong.</summary>
    [Theory]
    [InlineData("", "1.2.3", 64, "", "1.2.3")]
    [InlineData("Other", "1.2.3", 64, "Other", "1.2.3")]
    [InlineData("WaveLab MCP ", "1.2.3", 64, "WaveLab MCP ", "1.2.3")]
    [InlineData("WaveLab MCP invalid!", "1.2.3", 64, "WaveLab MCP invalid!", "1.2.3")]
    [InlineData("WaveLab MCP 4F7A21C9", "", 64, "WaveLab MCP 4F7A21C9", "")]
    [InlineData("WaveLab MCP 4F7A21C9", "1.2.3", 0, "WaveLab MCP 4F7A21C9", "1.2.3")]
    [InlineData("WaveLab MCP 4F7A21C9", "1.2.3", 64, "WaveLab MCP 00000000", "1.2.3")]
    [InlineData("WaveLab MCP 4F7A21C9", "1.2.3", 64, "WaveLab MCP 4F7A21C9", "1.2.4")]
    public void AProofWithAWrongValueIsUnclear(string name, string version, int digits, string manifestName, string manifestVersion) =>
        AssertUnclear(ProofOf(name, version, digits, manifestName, manifestVersion));

    /// <summary>Control for the cases above.</summary>
    [Fact]
    public void AProofWithoutAWrongValueIsOwn()
    {
        fixture.Place.StoreProof(Proof, ProofOf("WaveLab MCP 4F7A21C9", "1.2.3", 64, "WaveLab MCP 4F7A21C9", "1.2.3"));

        Assert.Equal(new ClientResult(ClientOutcome.Own, desktop.Package, Extension: "WaveLab MCP 4F7A21C9, Version 1.2.3"), desktop.ShowOrigin());
    }

    private static string ProofOf(string name, string version, int digits, string manifestName, string manifestVersion) =>
        JsonSerializer.Serialize(new DesktopProof(name, version, new string('A', digits),
            new JsonObject { ["display_name"] = manifestName, ["version"] = manifestVersion }.ToJsonString()));

    private void AssertUnclear(string proof)
    {
        fixture.Place.StoreProof(Proof, proof);

        var result = desktop.ShowOrigin();

        Assert.Equal(new ClientResult(ClientOutcome.Changed), result);
        Assert.Contains("kann die Herkunft nicht bestätigen", ClientTexts.DescribeDesktop(result), StringComparison.Ordinal);
        Assert.Equal(proof, fixture.Place.ReadProof(Proof));
    }

    [Theory]
    [InlineData(nameof(DesktopAnswer.NotAnswered), nameof(ClientOutcome.DesktopNotAnswered))]
    [InlineData(nameof(DesktopAnswer.Present), nameof(ClientOutcome.StillThere))]
    [InlineData(nameof(DesktopAnswer.Unsure), nameof(ClientOutcome.StillThere))]
    public void FileAndProofStayUntilTheExtensionIsGone(string answer, string expected)
    {
        desktop.Prepare(DesktopAnswer.Absent);
        desktop.ConfirmInstalled();

        Assert.Equal(expected, desktop.ConfirmRemoved(Enum.Parse<DesktopAnswer>(answer)).Outcome.ToString());
        Assert.Equal((true, true), (File.Exists(desktop.Package), fixture.Place.HasProof(Proof)));

        Assert.Equal(ClientOutcome.Removed, desktop.ConfirmRemoved(DesktopAnswer.Absent).Outcome);
        Assert.False(desktop.LeavesFiles);
        Assert.Equal(ClientOutcome.Removed, desktop.ConfirmRemoved(DesktopAnswer.Absent).Outcome);
    }

    [Fact]
    public void AProofWithoutTheFileIsStillKnown()
    {
        desktop.Prepare(DesktopAnswer.Absent);
        desktop.ConfirmInstalled();
        File.Delete(desktop.Package);

        Assert.True(desktop.LeavesFiles);
        Assert.Equal(ClientOutcome.Own, desktop.ShowOrigin().Outcome);
    }

    /// <summary>Only Windows refuses to delete a file that is in use.</summary>
    [Fact]
    public void AFileThatCannotBeDeletedKeepsItsProof()
    {
        desktop.Prepare(DesktopAnswer.Absent);
        desktop.ConfirmInstalled();

        ClientResult result;
        using (File.Open(desktop.Package, FileMode.Open, FileAccess.Read, FileShare.None))
            result = desktop.ConfirmRemoved(DesktopAnswer.Absent);

        Assert.Equal(OperatingSystem.IsWindows() ? new ClientResult(ClientOutcome.FileFailed, desktop.Package) : new ClientResult(ClientOutcome.Removed), result);
        Assert.Equal(OperatingSystem.IsWindows(), fixture.Place.HasProof(Proof));
    }

    private void AssertNotConfirmed()
    {
        var result = desktop.ConfirmInstalled();

        Assert.Equal(new ClientResult(ClientOutcome.NotConfirmed, desktop.Package), result);
        Assert.Contains("ist nicht festgehalten", ClientTexts.DescribeDesktop(result), StringComparison.Ordinal);
        Assert.Equal(ClientOutcome.NoProof, desktop.ShowOrigin().Outcome);
    }

    private void ReplaceManifest(Func<string, string> change)
    {
        using var archive = ZipFile.Open(desktop.Package, ZipArchiveMode.Update);
        var entry = archive.GetEntry("manifest.json")!;
        string text;
        using (var reader = new StreamReader(entry.Open()))
            text = reader.ReadToEnd();
        entry.Delete();
        using var writer = new StreamWriter(archive.CreateEntry("manifest.json").Open());
        writer.Write(change(text));
    }

    private void AssertNothingPrepared(ClientResult expected, DesktopAnswer answer = DesktopAnswer.Absent)
    {
        Assert.Equal(expected, desktop.Prepare(answer));
        Assert.Empty(fixture.Opened);
        Assert.False(Directory.Exists(fixture.Place.Data));
    }
}
