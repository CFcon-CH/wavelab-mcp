using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Windows.Profile;

/// <summary>The profile decision captured before admission, and the proof of the instance reached later.</summary>
public sealed class ConnectionProfile
{
    private readonly Func<Version?> verifyProcess;

    private ConnectionProfile(ErrorCode? block, Func<Version?> verifyProcess)
    {
        Block = block;
        this.verifyProcess = verifyProcess;
    }

    // No approved COM binding exists in the offline product. In particular, do not probe registration here.
    public static ConnectionProfile Unqualified { get; } = new(ErrorCode.ProfileMismatch, () => null);

    public ErrorCode? Block { get; }

    public Version? VerifyProcess() => verifyProcess();

    /// <param name="reached">Cached evidence from this COM binding, not an independently selected process.</param>
    internal static ConnectionProfile Check(RegisteredContract contract, ApprovedBuild approved, Func<ProcessImage?> reached) =>
        new(VersionProfile.CheckRegistration(contract, approved).Status == ProfileStatus.Match ? null : ErrorCode.ProfileMismatch,
            () => VersionProfile.CheckProcess(contract, reached(), approved).VerifiedVersion);
}