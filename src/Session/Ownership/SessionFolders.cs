using System.Globalization;

namespace WaveLab.Mcp.Session.Ownership;

/// <summary>All paths of one user and one WaveLab target version. The journal belongs to exactly one computer.</summary>
public sealed class SessionFolders
{
    /// <summary>Main version of WaveLab. An update within it keeps ownership, journal and block.</summary>
    public const string PilotVersion = "13";

    internal const string SetupLockName = "setup.lock";
    internal const string OwnershipName = "ownership";
    internal const string PublishTempName = "publish.tmp";

    public SessionFolders(string root, string targetVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentException.ThrowIfNullOrEmpty(targetVersion);
        TargetVersion = targetVersion;
        Journal = Path.Combine(root, "CFcon", "WaveLabMcp", targetVersion);
        Setup = Path.Combine(root, "CFcon", "WaveLabMcpSetup", targetVersion);
    }

    public string TargetVersion { get; }

    public string Journal { get; }

    public string Setup { get; }

    internal string Ownership => Path.Combine(Journal, OwnershipName);
    internal string JournalFile => Path.Combine(Journal, "journal.jsonl");
    internal string Published => Path.Combine(Journal, "published");
    internal string PublishTemp => Path.Combine(Published, PublishTempName);
    internal string ProofFile => Path.Combine(Setup, "installation.json");
    internal string SetupLock => Path.Combine(Setup, SetupLockName);

    /// <summary>%LOCALAPPDATA% on Windows, ~/Library/Application Support on macOS.</summary>
    public static SessionFolders ForCurrentUser() => new(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), PilotVersion);

    internal static string PublicationName(long number) =>
        string.Create(CultureInfo.InvariantCulture, $"p-{number:D20}.json");

    internal string PublicationFile(long number) => Path.Combine(Published, PublicationName(number));

    internal static string SetupTemp(string folder, Guid installation) => Path.Combine(folder, $"setup-{installation:D}.tmp");

    /// <summary>A link would lead out of the checked folder.</summary>
    internal static bool IsTrusted(IHostPlatform platform, string folder) =>
        new DirectoryInfo(folder).LinkTarget is null && platform.IsTrusted(folder);
}
