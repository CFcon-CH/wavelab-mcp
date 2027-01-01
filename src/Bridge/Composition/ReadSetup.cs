using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>What else runs on this computer. Everything but <see cref="Clear"/> prevents the setup.</summary>
public enum SurroundingsFinding
{
    /// <summary>First on purpose. The list of processes is missing or incomplete, so it names nobody.</summary>
    Unclear,
    Clear,
    WaveLab,
    OtherBridge,
    WaveLabAndBridge,
}

/// <param name="Surroundings">The last finding. It matters only for <see cref="SetupOutcome.SurroundingsNotClear"/>.</param>
public sealed record ReadSetup(SetupOutcome Outcome, SurroundingsFinding Surroundings);
