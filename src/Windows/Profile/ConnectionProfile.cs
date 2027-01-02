using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;

namespace WaveLab.Mcp.Windows.Profile;

/// <summary>The profile decision captured before admission, and the proof of the instance reached later.</summary>
public sealed class ConnectionProfile
{
    private readonly Func<Version?> verifyProcess;
    private readonly Func<(VerifiedWaveLab? Proof, StartProofFailure? Failure)> verifyInstance;

    private ConnectionProfile(ErrorCode? block, Func<Version?> verifyProcess,
        Func<(VerifiedWaveLab? Proof, StartProofFailure? Failure)> verifyInstance)
    {
        Block = block;
        this.verifyProcess = verifyProcess;
        this.verifyInstance = verifyInstance;
    }

    // No approved COM binding exists in the offline product. In particular, do not probe registration here.
    public static ConnectionProfile Unqualified { get; } = new(ErrorCode.ProfileMismatch, () => null,
        () => (null, new(StartProofStep.Version, StartProofStatus.Conflict)));

    public ErrorCode? Block { get; }

    public Version? VerifyProcess() => verifyProcess();

    /// <summary>The caller owns the returned process proof independently of the COM host.</summary>
    /// <remarks>Dispose the process proof when it is no longer needed.</remarks>
    public VerifiedWaveLab? VerifyInstance() => verifyInstance().Proof;

    /// <summary>Transfers proof to the start path or supplies a bounded failure for diagnostics.</summary>
    public VerifiedWaveLab? VerifyStartInstance()
    {
        var (proof, failure) = verifyInstance();
        return failure is null ? proof : throw new StartProofException(failure);
    }

    /// <param name="reached">Cached evidence from this COM binding, not an independently selected process.</param>
    internal static ConnectionProfile Check(RegisteredContract contract, ApprovedBuild approved, Func<ProcessImage?> reached) =>
        new(VersionProfile.CheckRegistration(contract, approved).Status == ProfileStatus.Match ? null : ErrorCode.ProfileMismatch,
            () => VersionProfile.CheckProcess(contract, reached(), approved).VerifiedVersion,
            () =>
            {
                var image = reached();
                var check = VersionProfile.CheckProcess(contract, image, approved);
                if (check.Status == ProfileStatus.Unreadable)
                    return (null, new(StartProofStep.Version, StartProofStatus.Unavailable));
                if (check.VerifiedVersion is not { } version)
                    return (null, new(StartProofStep.Version, StartProofStatus.Conflict));
                if (image!.Process is not { } held)
                    return (null, new(StartProofStep.Attach, StartProofStatus.Unavailable));
                var process = held.Duplicate(out int? hr);
                return process is null ? (null, new(StartProofStep.Attach, StartProofStatus.Unavailable, hr)) : (new(version, process), null);
            });
}