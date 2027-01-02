using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.Profile;

/// <summary>The profile decision captured before admission, and the proof of the instance reached later.</summary>
public sealed class ConnectionProfile
{
    private readonly Func<Version?> verifyProcess;
    private readonly Func<VerifiedWaveLab?> verifyInstance;

    private ConnectionProfile(ErrorCode? block, Func<Version?> verifyProcess, Func<VerifiedWaveLab?> verifyInstance)
    {
        Block = block;
        this.verifyProcess = verifyProcess;
        this.verifyInstance = verifyInstance;
    }

    // No approved COM binding exists in the offline product. In particular, do not probe registration here.
    public static ConnectionProfile Unqualified { get; } = new(ErrorCode.ProfileMismatch, () => null, () => null);

    public ErrorCode? Block { get; }

    public Version? VerifyProcess() => verifyProcess();

    /// <summary>The caller owns the returned process proof independently of the COM host.</summary>
    /// <remarks>Dispose the process if it implements IDisposable when the proof is no longer needed.</remarks>
    public VerifiedWaveLab? VerifyInstance() => verifyInstance();

    /// <param name="reached">Cached evidence from this COM binding, not an independently selected process.</param>
    internal static ConnectionProfile Check(RegisteredContract contract, ApprovedBuild approved, Func<ProcessImage?> reached) =>
        new(VersionProfile.CheckRegistration(contract, approved).Status == ProfileStatus.Match ? null : ErrorCode.ProfileMismatch,
            () => VersionProfile.CheckProcess(contract, reached(), approved).VerifiedVersion,
            () =>
            {
                var image = reached();
                if (VersionProfile.CheckProcess(contract, image, approved).VerifiedVersion is not { } version)
                    return null;
                return image?.Process?.Duplicate() is { } process ? new(version, process) : null;
            });
}