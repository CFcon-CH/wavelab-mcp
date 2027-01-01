namespace WaveLab.Mcp.Windows.LoudnessAccess;

/// <summary>The choice made in the bridge app. Nothing else can set it or ask for it.</summary>
public interface IChosenFolder
{
    /// <summary>Null while measuring is off.</summary>
    ChosenFolder? Current { get; }
}
