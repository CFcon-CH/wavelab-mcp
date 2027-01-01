namespace WaveLab.Mcp.App.Texts;

/// <summary>The content of the window as short lines for the tray menu.</summary>
internal static class TrayLines
{
    /// <summary>A menu does not wrap its lines, and Avalonia cuts them off at a fixed width.</summary>
    private const int Width = 54;
    private const string Indent = "    ";

    public static IReadOnlyList<string> From(WindowContent content)
    {
        var lines = new List<string>
        {
            content.Summary,
            $"{AppTexts.Bridge}: {content.Bridge}",
            $"{content.WaveLabLabel}: {content.WaveLab}",
        };
        Add(lines, AppTexts.OpenOrder, content.OpenOrder is { } open ? [open] : [], content.OpenOrderError);
        lines.Add($"{AppTexts.Queue}: {content.QueueSummary}");
        AddRows(lines, content.Queue);
        Add(lines, AppTexts.Detached, content.Detached, null);
        Add(lines, $"{AppTexts.LastFailure}: {content.LastFailure?.Time}", [], content.LastFailure);
        return lines;
    }

    private static void Add(List<string> lines, string title, IReadOnlyList<ContentRow> rows, ContentError? error)
    {
        if (rows.Count == 0 && error is null)
            return;
        lines.Add(title);
        AddRows(lines, rows);
        if (error is null)
            return;
        AddWrapped(lines, error.Text);
        lines.Add(Indent + error.Code);
    }

    private static void AddRows(List<string> lines, IReadOnlyList<ContentRow> rows)
    {
        foreach (var row in rows)
            AddWrapped(lines, $"{row.State}: {row.Name}, {row.Time}");
    }

    /// <summary>Only for fixed texts of this program. Each of their words is shorter than a line.</summary>
    private static void AddWrapped(List<string> lines, string text)
    {
        string rest = text;
        while (rest.Length > Width)
        {
            int end = rest.LastIndexOf(' ', Width);
            lines.Add(Indent + rest[..end]);
            rest = rest[(end + 1)..];
        }
        lines.Add(Indent + rest);
    }
}
