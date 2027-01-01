using WaveLab.Mcp.Bridge.Dispatch;
using WaveLab.Mcp.Bridge.Loudness.Service;
using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Ownership;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Transport.Listener;

namespace WaveLab.Mcp.Bridge.Composition;

/// <summary>Signature of <see cref="BridgeListener.ServeAsync"/>.</summary>
public delegate Task<ErrorCode?> Listen(ISessionOwnership ownership,
    Func<Guid, BridgeMessage, CancellationToken, ValueTask<BridgeMessage>> dispatch, ConnectionReports reports, TimeProvider clock,
    CancellationToken cancellationToken);

/// <summary>What a bridge is made of. The defaults are the product, everything else is set by tests or later slices.</summary>
public sealed record HostParts(IHostPlatform Platform, ISessionOwnership Ownership, SessionFolders Folders, ProcessIdentity Process)
{
    public TimeProvider Clock { get; init; } = TimeProvider.System;
    public Listen Listen { get; init; } = BridgeListener.ServeAsync;
    public ICapabilityRegistry Capabilities { get; init; } = new CapabilityRegistry();
    public IDispatchPermission Permission { get; init; } = new NoPermission();

    /// <summary>Diagnostic view of the handoff policy, supplied with <see cref="Permission"/>. Null: none permitted.</summary>
    public Func<CapabilityName, bool>? Permits { get; init; }

    /// <summary>Reads the last readiness observation without any platform call. Null: not available.</summary>
    public Func<ReadinessFinding?>? ReadReadiness { get; init; }

    public IReconciliation Reconciliation { get; init; } = new NoReconciliation();

    /// <summary>Set together with <see cref="Measuring"/>, both for the same folder.</summary>
    public IAudioFileAccess AudioFiles { get; init; } = new NoChosenFolder();

    /// <summary>Off until the user can choose a folder in the bridge app.</summary>
    public IMeasurementSwitch Measuring { get; init; } = new NoChosenFolder();

    /// <summary>Null: the end of an unclear order cannot be proven.</summary>
    public IActivationEvidence? Activations { get; init; }

    /// <summary>Process numbers and names for the check before and after the confirmation.</summary>
    public Func<IReadOnlyDictionary<int, string>> ReadProcesses { get; init; } = SurroundingsCheck.ReadProcesses;

    /// <summary>Off until the client has decided the case "proof and journal both lost without a trace".</summary>
    public bool ReadingUnlocked { get; init; }

    /// <summary>The permission to read is decided for Windows only.</summary>
    public bool OnWindows { get; init; } = OperatingSystem.IsWindows();

    /// <exception cref="PlatformNotSupportedException">Neither Windows nor macOS.</exception>
    public static HostParts ForThisComputer()
    {
        var platform = HostPlatforms.Detect();
        var folders = SessionFolders.ForCurrentUser();
        return new HostParts(platform, new SessionOwnership(platform, folders), folders, HostPlatforms.CurrentProcess());
    }
}
