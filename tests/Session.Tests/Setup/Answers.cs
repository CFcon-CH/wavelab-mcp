using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Release;
using WaveLab.Mcp.Session.Setup;

namespace WaveLab.Mcp.Session.Tests.Setup;

/// <summary>
/// Stands in for everything the product cannot prove or ask yet. Nothing it says is evidence of a first installation,
/// of ended activations or of a confirmation.
/// </summary>
internal sealed class Answers : IFirstInstallationProof, ISurroundingsCheck, IReadConfirmation, IActivationEvidence
{
    public bool FirstInstallation { get; set; } = true;

    /// <summary>One answer per check, in order.</summary>
    public Queue<bool> Surroundings { get; } = new([true, true]);

    public bool Confirmed { get; set; } = true;
    public bool ActivationsEnded { get; set; } = true;

    /// <summary>Runs while the question is open.</summary>
    public Action Asking { get; set; } = () => { };

    public int Questions { get; private set; }

    public Task<bool> ProveAsync()
    {
        Questions++;
        Asking();
        return Task.FromResult(FirstInstallation);
    }

    public Task<bool> AreClearAsync() => Task.FromResult(Surroundings.Dequeue());

    public Task<bool> AskAsync()
    {
        Questions++;
        Asking();
        return Task.FromResult(Confirmed);
    }

    public Task<bool> AllEndedAsync(JournalEntry entry)
    {
        Asking();
        return Task.FromResult(ActivationsEnded);
    }
}
