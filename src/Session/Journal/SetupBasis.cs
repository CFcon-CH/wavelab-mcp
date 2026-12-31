namespace WaveLab.Mcp.Session.Journal;

/// <summary>What the setup relied on. It is written once and nothing turns one value into the other.</summary>
public enum SetupBasis
{
    /// <summary>First on purpose: the weaker value. The user confirmed it, nothing is proven. Reading only.</summary>
    ReadOnly,

    /// <summary>The first installation was positively proven.</summary>
    Proven,
}
