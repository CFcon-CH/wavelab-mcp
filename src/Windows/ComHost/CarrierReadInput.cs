namespace WaveLab.Mcp.Windows.ComHost;

/// <summary>Bridge-owned locked script, private input and output, and approved format preset.</summary>
public sealed record CarrierReadInput(string ScriptPath, string CarrierPath, string TargetPath, string FormatPreset);