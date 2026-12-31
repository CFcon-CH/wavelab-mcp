using System.Xml.Linq;

namespace WaveLab.Gate;

public sealed record Counts(int Lines, int MissedLines, int Branches, int MissedBranches);

public sealed class CoverageData
{
    private readonly Dictionary<(string Path, int Line, string Slot), bool> hits = [];
    public IEnumerable<string> Files => hits.Keys.Select(key => key.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
    public void Add(string path, int line, string slot, bool hit)
    {
        var key = (path, line, slot);
        hits[key] = hits.GetValueOrDefault(key) || hit;
    }

    public void Merge(CoverageData other)
    {
        foreach (var (key, hit) in other.hits)
            Add(key.Path, key.Line, key.Slot, hit);
    }

    public Counts Count()
    {
        var lines = hits.Where(pair => pair.Key.Slot.Length == 0).ToArray();
        var branches = hits.Where(pair => pair.Key.Slot.Length != 0).ToArray();
        return new Counts(lines.Length, lines.Count(pair => !pair.Value), branches.Length, branches.Count(pair => !pair.Value));
    }

    public XDocument ToImport()
    {
        var files = hits.GroupBy(pair => pair.Key.Path).OrderBy(group => group.Key, StringComparer.Ordinal);
        return new XDocument(new XElement("coverage", new XAttribute("version", 1), files.Select(file =>
            new XElement("file", new XAttribute("path", file.Key), file.GroupBy(pair => pair.Key.Line)
                .OrderBy(group => group.Key).Select(ImportLine)))));
    }

    private static XElement ImportLine(IGrouping<int, KeyValuePair<(string Path, int Line, string Slot), bool>> line)
    {
        var slots = line.Where(pair => pair.Key.Slot.Length != 0).ToArray();
        return new XElement("lineToCover", new XAttribute("lineNumber", line.Key),
            new XAttribute("covered", line.Single(pair => pair.Key.Slot.Length == 0).Value),
            slots.Length == 0 ? null : new XAttribute("branchesToCover", slots.Length),
            slots.Length == 0 ? null : new XAttribute("coveredBranches", slots.Count(pair => pair.Value)));
    }
}

public static class CoverageReports
{
    public static void Read(string report, string checkout, GateProject[] inventory, CoverageData result,
        string? validationRoot = null, GateProject? testDouble = null)
    {
        if (!File.Exists(report))
            throw new InvalidDataException($"coverage report missing: {Path.GetFileName(report)}");
        if (new FileInfo(report).Length == 0)
            throw new InvalidDataException($"coverage report empty: {Path.GetFileName(report)}");
        var xml = XDocument.Load(report);
        var root = xml.Element("CoverageSession");
        var modules = root?.Element("Modules")?.Elements("Module").ToArray();
        if (modules is null || modules.Length == 0)
            throw new InvalidDataException("coverage report empty: no modules");
        VerifySummary(root!, modules.SelectMany(module => module.Descendants("SequencePoint")).ToArray(),
            modules.SelectMany(module => module.Descendants("BranchPoint")).ToArray());
        foreach (var module in modules)
            ReadModule(module, checkout, validationRoot ?? Directory.GetCurrentDirectory(), inventory, result, testDouble);
    }

    private static void ReadModule(XElement module, string checkout, string validationRoot, GateProject[] inventory,
        CoverageData result, GateProject? testDouble)
    {
        string name = module.Element("ModuleName")?.Value ?? throw new InvalidDataException("coverage report incomplete: no module name");
        if (name == "TestDoubles")
        {
            if (testDouble is null)
                throw new InvalidDataException($"coverage report misassigned: module {name}");
            // Validate points in the original report without adding test code to product evidence.
            ReadPoints(module, checkout, validationRoot, testDouble, name, new CoverageData());
            return;
        }
        var project = inventory.SingleOrDefault(p => Path.GetFileNameWithoutExtension(p.Path) == name);
        if (project is null || project.Test || project.Sources.Length == 0)
            throw new InvalidDataException($"coverage report misassigned: module {name}");
        ReadPoints(module, checkout, validationRoot, project, name, result);
    }

    private static void ReadPoints(XElement module, string checkout, string validationRoot, GateProject project,
        string name, CoverageData result)
    {
        var files = module.Descendants("File").ToDictionary(file => Required(file, "uid"),
            file => RelativeSource(Required(file, "fullPath"), checkout));
        foreach (string path in files.Values)
            if (!project.Sources.Contains(path, StringComparer.Ordinal))
                throw new InvalidDataException($"coverage report misassigned: {name} -> {path}");
        var lengths = files.Values.Distinct(StringComparer.Ordinal).ToDictionary(path => path,
            path => File.ReadLines(Path.Combine(validationRoot, path)).Count(), StringComparer.Ordinal);
        var sequence = module.Descendants("SequencePoint").ToArray();
        var branches = module.Descendants("BranchPoint").ToArray();
        // Coverlet emits an empty module for the referenced TestDoubles project before it contains code.
        if (sequence.Length == 0 && (!project.Test || files.Count + branches.Length != 0))
            throw new InvalidDataException($"coverage report incomplete: module {name} has no sequence points");
        foreach (var point in sequence)
            Add(point, "", files, lengths, result);
        foreach (var point in branches)
        {
            var method = point.Ancestors("Method").FirstOrDefault()?.Element("Name")?.Value
                ?? throw new InvalidDataException("coverage report incomplete: branch without method");
            string slot = $"{method}:{Required(point, "offset")}:{Required(point, "path")}:{Required(point, "ordinal")}";
            Add(point, slot, files, lengths, result);
        }
    }

    private static void VerifySummary(XElement session, XElement[] sequence, XElement[] branches)
    {
        var summary = session.Element("Summary") ?? throw new InvalidDataException("coverage report incomplete: missing summary");
        if ((int?)summary.Attribute("numSequencePoints") != sequence.Length || (int?)summary.Attribute("numBranchPoints") != branches.Length
            || (int?)summary.Attribute("visitedSequencePoints") != sequence.Count(Visited)
            || (int?)summary.Attribute("visitedBranchPoints") != branches.Count(Visited))
            throw new InvalidDataException("coverage report incomplete: point counts disagree with session summary");
    }

    private static void Add(XElement point, string slot, Dictionary<string, string> files, Dictionary<string, int> lengths, CoverageData result)
    {
        if (!files.TryGetValue(Required(point, "fileid"), out string? path))
            throw new InvalidDataException("coverage report misassigned: unknown file ID");
        int line = (int?)point.Attribute("sl") ?? 0;
        if (line <= 0 || line > lengths[path])
            throw new InvalidDataException($"coverage report misassigned: invalid source coordinate in {path}");
        result.Add(path, line, slot, Visited(point));
    }

    private static bool Visited(XElement point) => (int?)point.Attribute("vc") switch
    {
        < 0 or null => throw new InvalidDataException("coverage report incomplete: invalid visit count"),
        > 0 => true,
        _ => false,
    };

    private static string Required(XElement item, string name) => (string?)item.Attribute(name)
        ?? throw new InvalidDataException($"coverage report incomplete: missing {name}");

    private static string RelativeSource(string raw, string checkout)
    {
        string prefix = checkout.Replace('\\', '/').TrimEnd('/') + '/';
        string path = raw.Replace('\\', '/');
        var comparison = prefix.Contains(':', StringComparison.Ordinal) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(prefix, comparison))
            throw new InvalidDataException("coverage report misassigned: source outside checkout");
        return path[prefix.Length..];
    }
}
