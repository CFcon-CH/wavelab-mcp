using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Tools;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>
/// Compares the list with the last one the client knows of and reports each difference once. Until its first list that is the
/// list without any release. The collection itself stays empty: with it the SDK announces <c>listChanged</c> and sends each
/// report the way of the negotiated version, which is <c>notifications/tools/list_changed</c> after <c>initialize</c> and
/// the same message on a requested <c>subscriptions/listen</c> since 2026-07-28.
/// </summary>
internal sealed class ToolListChanges(ToolList tools, BridgeLink link) : McpServerPrimitiveCollection<McpServerTool>
{
    private readonly Lock comparing = new();
    private IList<Tool> known = tools.Visible([]);
    private bool open;

    /// <summary>The list for an answer.</summary>
    public IList<Tool> Show()
    {
        using Lock.Scope alone = comparing.EnterScope();
        return Compare();
    }

    /// <summary>The client may receive reports from now on. What has changed before follows at once.</summary>
    public void Open()
    {
        using Lock.Scope alone = comparing.EnterScope();
        open = true;
        Compare();
    }

    public void Check()
    {
        using Lock.Scope alone = comparing.EnterScope();
        if (open)
            Compare();
    }

    private IList<Tool> Compare()
    {
        IList<Tool> visible = tools.Visible(link.Released);
        if (open && !known.SequenceEqual(visible))
            RaiseChanged();
        return known = visible;
    }
}
