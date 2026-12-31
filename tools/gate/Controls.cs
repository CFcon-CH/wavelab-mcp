using System.Xml.Linq;

namespace WaveLab.Gate;

public static class Controls
{
    private const string Prefix = "control/s0a-";
    private static readonly string[] Names = ["line", "branch", "duplication", "report-missing", "report-empty",
        "report-incomplete", "report-misassigned", "off-solution"];

    public static string Select(string branch) => branch.StartsWith(Prefix, StringComparison.Ordinal)
        && Names.Contains(branch[Prefix.Length..], StringComparer.Ordinal) ? branch[Prefix.Length..] : "";

    public static string Report(string control, string report)
    {
        if (!control.StartsWith("report-", StringComparison.Ordinal))
            return report;
        // Preserve the original runner artifact. Only the verifier sees this copy.
        string altered = Path.Combine(Path.GetDirectoryName(report)!, "control.opencover.xml");
        switch (control)
        {
            case "report-missing": return altered;
            case "report-empty": File.WriteAllBytes(altered, []); return altered;
            case "report-incomplete":
            case "report-misassigned":
                var xml = XDocument.Load(report);
                if (control == "report-incomplete")
                    xml.Descendants("SequencePoint").First().Remove();
                else
                    xml.Descendants("ModuleName").First().Value = "WrongProject";
                xml.Save(altered);
                return altered;
            default: throw new InvalidDataException("unknown report control");
        }
    }
}
