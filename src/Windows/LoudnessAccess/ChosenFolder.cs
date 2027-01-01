namespace WaveLab.Mcp.Windows.LoudnessAccess;

/// <summary>One folder as it was when the user chose it. Obtained from <see cref="LoudnessFileAccess.Choose"/>.</summary>
/// <param name="Identity">
/// Volume and file number. Another folder that later takes the same path has another identity and is not accepted.
/// </param>
public sealed record ChosenFolder(string Path, string Identity);
