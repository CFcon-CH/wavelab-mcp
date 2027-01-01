using System.Text.Json;
using WaveLab.Mcp.App.Clients;

namespace WaveLab.Mcp.App.Tests.Clients;

public sealed class ClaudeSourcesTests : IDisposable
{
    private const string WaveLab = """{"mcpServers":{"WaveLab":{"command":"x"}}}""";
    private const string SamePath = """{"mcpServers":{"sound":{"command":"c:/users/müller/appdata/local/programs/wavelab mcp bridge/adapter.exe"}}}""";
    private readonly ClientFixture fixture = new();
    private readonly string project;

    public ClaudeSourcesTests() => project = Directory.CreateDirectory(Path.Combine(fixture.Home, "project")).FullName;

    public void Dispose() => fixture.Dispose();

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"projects":{}}""")]
    [InlineData("""{"mcpServers":{"other":{"command":"x"},"web":{"url":"https://example.com"}}}""")]
    [InlineData("""{"mcpServers":{"other":{"command":null}}}""")]
    public void SettingsWithoutWaveLabAreFree(string? settings)
    {
        if (settings is not null)
            File.WriteAllText(fixture.ClaudeSettings, settings);

        Assert.Null(Look());
    }

    [Theory]
    [InlineData(WaveLab, true)]
    [InlineData(SamePath, true)]
    [InlineData("""{"projects":{"x":""" + WaveLab + "}}", true)]
    [InlineData("", false)]
    [InlineData("[]", false)]
    [InlineData("""{"mcpServers":[]}""", false)]
    [InlineData("""{"mcpServers":{"other":"x"}}""", false)]
    [InlineData("""{"mcpServers":{"other":{"command":1}}}""", false)]
    [InlineData("""{"mcpServers":{},"mcpServers":{}}""", false)]
    [InlineData("""{"projects":[]}""", false)]
    public void SettingsWithWaveLabOrInAnUnknownFormStop(string settings, bool taken)
    {
        File.WriteAllText(fixture.ClaudeSettings, settings);

        Assert.Equal(new SourceFinding(fixture.ClaudeSettings, taken), Look());
    }

    [Theory]
    [InlineData(WaveLab, true)]
    [InlineData(SamePath, true)]
    [InlineData("{", false)]
    public void TheFileOfAKnownProjectStops(string content, bool taken)
    {
        string file = Path.Combine(project, ".mcp.json");
        File.WriteAllText(file, content);
        WriteProjects(fixture.Home, project);

        Assert.Equal(new SourceFinding(file, taken), Look());
    }

    [Fact]
    public void AProjectWithoutFileOrWithoutFolderIsFree()
    {
        File.WriteAllText(Path.Combine(project, ".mcp.json"), """{"mcpServers":{}}""");
        WriteProjects(project, fixture.Home, Path.Combine(fixture.Home, "deleted"));

        Assert.Null(Look());
    }

    /// <summary>On Windows the second path is on a drive that does not exist. Elsewhere it is no full path either.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData(@"B:\project")]
    public void AProjectThatCannotBeReachedStops(string folder)
    {
        WriteProjects(folder);

        Assert.Equal(new SourceFinding(Path.Combine(folder, ".mcp.json"), false), Look());
    }

    private void WriteProjects(params string[] folders) => File.WriteAllText(fixture.ClaudeSettings,
        JsonSerializer.Serialize(new { projects = folders.ToDictionary(folder => folder, _ => new { allowedTools = Array.Empty<string>() }) }));

    private SourceFinding? Look() => new ClaudeSources(fixture.ClaudeSettings, ClientFixture.Adapter).Look();
}
