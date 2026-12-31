using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Setup;
using WaveLab.Mcp.Session.Tests.Setup;

namespace WaveLab.Mcp.Session.Tests.Ownership;

/// <summary>An own root and an own target version per test, so that no two tests share an ownership.</summary>
internal sealed class TempFolders : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"wavelab-s2b-{Guid.NewGuid():N}");

    public string Version { get; } = $"13-{Guid.NewGuid():N}";

    public SessionFolders Folders => new(Root, Version);

    /// <summary>Set up with the proof from the test double. That is no qualified proof of a first installation.</summary>
    public static async Task<TempFolders> SetUpAsync(SetupBasis basis = SetupBasis.Proven)
    {
        var temp = new TempFolders();
        Assert.Equal(SetupOutcome.Completed, await temp.RunSetupAsync(basis));
        return temp;
    }

    public async Task<SetupOutcome> RunSetupAsync(SetupBasis basis = SetupBasis.Proven, FaultyPlatform? platform = null, Answers? answers = null)
    {
        platform ??= new FaultyPlatform();
        answers ??= new Answers();
        using var ownership = new SessionOwnership(platform, Folders);
        Assert.Null(ownership.Acquire());
        var setup = new SessionSetup(ownership, Folders, platform, TimeProvider.System);
        return basis == SetupBasis.Proven ? await setup.InstallAsync(answers) : await setup.AllowReadingAsync(answers, answers);
    }

    /// <summary>All files with their content, without the locks.</summary>
    public Dictionary<string, string> Snapshot() => Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
        .Where(path => !path.EndsWith(".lock", StringComparison.Ordinal))
        .ToDictionary(path => Path.GetRelativePath(Root, path), File.ReadAllText);

    public void Dispose()
    {
        if (Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }
}
