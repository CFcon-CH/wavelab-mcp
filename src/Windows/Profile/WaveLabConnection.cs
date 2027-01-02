using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using WaveLab.Mcp.Contracts.Deadlines;
using WaveLab.Mcp.Contracts.Messages;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Windows.ComHost;

[assembly: InternalsVisibleTo("WaveLabMcpBridge")]
[assembly: InternalsVisibleTo("S3Probe")]

namespace WaveLab.Mcp.Windows.Profile;

[SupportedOSPlatform("windows")]
internal sealed class WaveLabConnection
{
    internal static ApprovedBuild Approved { get; } = new(
        new("A1123938-CAE7-4D98-BC55-C7B4B6ED833A"), new(13, 0, 40, 1355),
        new("808D2544-8101-48C2-B3F9-CF4D3C2C2A0C"), "d.0",
        "7B7841BE30C10C8513993782DC57CA3C244AB77ACA8D2554C09AE17D8ED2B4DF");

    internal static RegisteredContract? ReadRegistration() =>
        RegisteredContractSource.FromWindowsRegistry().Read(Approved.ClassId).Contract;

    internal static WaveLabConnection ForThisComputer(TimeProvider clock) =>
        new(ReadRegistration(), Approved, clock, DispatchComSession.Open);

    internal WaveLabConnection(RegisteredContract? contract, ApprovedBuild approved, TimeProvider clock,
        Func<RegisteredContract, DispatchComSession> open)
    {
        Profile = contract is null ? ConnectionProfile.Unqualified
            : ConnectionProfile.Check(contract, approved, () => null);
        if (contract is not null && Profile.Block is null)
            Factory = () => Bind(contract, approved, clock, open);
    }

    internal ConnectionProfile Profile { get; }
    internal Func<(IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure)>? Factory { get; }

    private static (IWaveLabHost Host, Func<VerifiedWaveLab?> Verify, Func<StartProofFailure?> ReadFailure) Bind(RegisteredContract contract,
        ApprovedBuild approved, TimeProvider clock, Func<RegisteredContract, DispatchComSession> open)
    {
        DispatchComSession? session = null;
        var profile = ConnectionProfile.Check(contract, approved, () => Volatile.Read(ref session)?.Reached);
        var host = new StaComHost(() =>
        {
            var opened = open(contract);
            Volatile.Write(ref session, opened);
            return opened;
        }, clock, DeadlineTable.Get(DeadlineKind.TotalStart).Limit);
        return (host, profile.VerifyStartInstance, () => Volatile.Read(ref session)?.ProofFailure);
    }
}
