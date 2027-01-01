using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace WaveLab.Mcp.Windows.Profile;

/// <summary>Reads the effective x64 local-server registration without loading the server or its type library.</summary>
internal sealed class RegisteredContractSource(
    Func<string, string?, object?> readValue, Func<string, string[]> readSubKeys)
{
    [SupportedOSPlatform("windows")]
    public static RegisteredContractSource FromWindowsRegistry() =>
        new(new Func<string, string?, object?>(ReadValue), new Func<string, string[]>(ReadSubKeys));

    [SupportedOSPlatform("windows")]
    internal static object? ReadValue(string path, string? name)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(path);
        return key?.GetValue(name);
    }

    [SupportedOSPlatform("windows")]
    internal static string[] ReadSubKeys(string path)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(path);
        return key is null ? [] : key.GetSubKeyNames();
    }

    public ContractRead Read(Guid classId)
    {
        var source = ProfileReason.RegistryUnavailable;
        try
        {
            var classKey = $@"CLSID\{classId:B}";
            var localServer = $@"{classKey}\LocalServer32";
            if (readValue(localServer, null) is not string command)
                return new(null, ProfileReason.ServerRegistrationMissing);

            // COM may supply ServerExecutable separately as lpApplicationName.
            // Refuse conflicting evidence instead of choosing one executable.
            var serverExecutable = readValue(localServer, "ServerExecutable");
            source = ProfileReason.ServerPathUnclear;
            string executable = ExecutablePath(command);
            if (serverExecutable is not null && !string.Equals(
                    executable, serverExecutable as string, StringComparison.OrdinalIgnoreCase))
                return new(null, source);

            source = ProfileReason.ExecutableVersionUnavailable;
            using var image = File.OpenRead(executable);
            var info = FileVersionInfo.GetVersionInfo(executable);
            if (string.IsNullOrWhiteSpace(info.FileVersion))
                return new(null, source);
            var fileVersion = new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart);

            source = ProfileReason.RegistryUnavailable;
            if (!Guid.TryParse(readValue($@"{classKey}\TypeLib", null) as string, out Guid libraryId))
                return new(null, ProfileReason.TypeLibraryRegistrationMissing);

            var libraries = RegisteredLibraries(libraryId).Take(2).ToArray();
            if (libraries.Length == 0)
                return new(null, ProfileReason.TypeLibraryRegistrationMissing);
            if (libraries.Length > 1)
                return new(null, ProfileReason.TypeLibraryRegistrationAmbiguous);

            source = ProfileReason.TypeLibraryFileUnavailable;
            var library = libraries[0];
            string path = FullPath(library.Path);
            using var stream = File.OpenRead(path);
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            return new(new(classId, executable, fileVersion, libraryId, library.Version, path, hash), ProfileReason.None);
        }
        catch (Exception error) when (IsReadFailure(error))
        {
            return new(null, source);
        }
    }

    private IEnumerable<(string Version, string Path)> RegisteredLibraries(Guid id)
    {
        string key = $@"TypeLib\{id:B}";
        foreach (string version in readSubKeys(key))
        {
            string versionKey = $@"{key}\{version}";
            foreach (string locale in readSubKeys(versionKey))
            {
                object? entry = readValue($@"{versionKey}\{locale}\win64", null);
                if (entry is string path)
                    yield return (version, path);
                else if (entry is not null)
                    throw new IOException("The type library entry is not a path.");
            }
        }
    }

    private static string ExecutablePath(string command)
    {
        string line = command.Trim();
        if (line.StartsWith('"'))
        {
            int end = line.IndexOf('"', 1);
            if (end < 0)
                throw new ArgumentException("The server path is not closed.");
            if (end + 1 < line.Length && !char.IsWhiteSpace(line[end + 1]))
                throw new ArgumentException("The server path does not end at an argument boundary.");
            return FullPath(line[1..end]);
        }

        // Refuse unquoted commands with whitespace: the executable boundary is not explicit.
        if (line.AsSpan().ContainsAny(" \t\r\n"))
            throw new ArgumentException("The server command is ambiguous.");
        return FullPath(line);
    }

    private static string FullPath(string path)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("An absolute path is required.");
        string normalized = Path.GetFullPath(path);
        if (normalized.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Network and device paths are not supported.");
        return normalized;
    }

    private static bool IsReadFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or SecurityException or ArgumentException;
}
