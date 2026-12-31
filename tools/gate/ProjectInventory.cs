namespace WaveLab.Gate;

public sealed record GateProject(string Path, string[] Sources, bool Test, bool Windows)
{
    public bool RunsOn(string runner) => !Windows || runner == "windows-2025";
}

public static class ProjectInventory
{
    public static GateProject[] Read() => Discover(ExternalCalls.Run("git", ["ls-files", "-z", "--", "src", "tests", "tools"])
        .Split('\0', StringSplitOptions.RemoveEmptyEntries));

    public static GateProject[] Discover(IEnumerable<string> entries)
    {
        var paths = entries.Order(StringComparer.Ordinal).ToArray();
        var projects = paths.Where(path => path.EndsWith(".csproj", StringComparison.Ordinal)).ToArray();
        var byDirectory = projects.ToDictionary(DirectoryOf, StringComparer.Ordinal);
        var byProject = projects.ToDictionary(path => path, _ => new List<string>(), StringComparer.Ordinal);
        foreach (string source in paths.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            string directory = DirectoryOf(source);
            while (directory.Length != 0 && !byDirectory.ContainsKey(directory))
                directory = DirectoryOf(directory);
            if (!byDirectory.TryGetValue(directory, out string? owner))
                throw new InvalidDataException($"inventory: source without project: {source}");
            byProject[owner].Add(source);
        }
        return projects.Select(path => new GateProject(path, byProject[path].ToArray(),
            path.StartsWith("tests/", StringComparison.Ordinal),
            path is "src/Windows/Windows.csproj" or "tests/Windows.Tests/Windows.Tests.csproj"
                or "src/App/App.csproj" or "tests/App.Tests/App.Tests.csproj")).ToArray();
    }

    public static HashSet<string> References(string project)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        AddReferences(project, found);
        return found;
    }

    private static void AddReferences(string project, HashSet<string> found)
    {
        string directory = DirectoryOf(project);
        foreach (var reference in System.Xml.Linq.XDocument.Load(project).Descendants("ProjectReference"))
        {
            string target = (string?)reference.Attribute("Include") ?? throw new InvalidDataException("ProjectReference has no path");
            string path = Path.GetRelativePath(Directory.GetCurrentDirectory(), Path.GetFullPath(Path.Combine(directory, target))).Replace('\\', '/');
            if (found.Add(path))
                AddReferences(path, found);
        }
    }

    public static string DirectoryOf(string path) => path[..Math.Max(0, path.LastIndexOf('/'))];
    public static bool HasTests(GateProject project) => project.Test && project.Sources.Length != 0
        && Path.GetFileNameWithoutExtension(project.Path).EndsWith(".Tests", StringComparison.Ordinal);
}
