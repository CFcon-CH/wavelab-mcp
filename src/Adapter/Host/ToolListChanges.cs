using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WaveLab.Mcp.Adapter.Tools;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>
/// Compares the list with what the client has seen last and reports each difference once. Before its first list a client has
/// nothing that could be outdated. The collection itself stays empty: with it the SDK announces <c>listChanged</c> and sends
/// each report the way of the negotiated version, which is <c>notifications/tools/list_changed</c> after <c>initialize</c>
/// and the same message on a requested <c>subscriptions/listen</c> since 2026-07-28.
/// </summary>
internal sealed class ToolListChanges(ToolList tools, BridgeLink link) : McpServerPrimitiveCollection<McpServerTool>
{
    private readonly Lock comparing = new();
    private IList<Tool>? shown;

    /// <summary>The list for an answer.</summary>
    public IList<Tool> Show()
    {
        using Lock.Scope alone = comparing.EnterScope();
        return Compare();
    }

    public void Check()
    {
        using Lock.Scope alone = comparing.EnterScope();
        if (shown is not null)
            Compare();
    }

    private IList<Tool> Compare()
    {
        IList<Tool> visible = tools.Visible(link.Released);
        if (shown is not null && !shown.SequenceEqual(visible))
            RaiseChanged();
        return shown = visible;
    }
}
