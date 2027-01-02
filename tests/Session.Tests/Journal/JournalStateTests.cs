using WaveLab.Mcp.Contracts.Errors;
using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Contracts.States;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Tests.Ownership;
using WaveLab.Mcp.Session.Tests.Release;

namespace WaveLab.Mcp.Session.Tests.Journal;

/// <summary>Every journal here has valid lines, hashes and names. Only the order or the values of its entries differ.</summary>
public sealed class JournalStateTests : IDisposable
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();
    private readonly TempFolders temp = new();

    public void Dispose() => temp.Dispose();

    private static SetupRecord Setup(SetupBasis basis = SetupBasis.Proven) => new(1, A, "", basis, 1);

    private static IntentRecord Intent(Guid id, long generation = 1, EffectClass effect = EffectClass.None) =>
        new(0, id, id, generation, effect, BridgeRun.Bridge.StartedAt, BridgeRun.Bridge);

    private static ProcessRecord Process(Guid id, int number = 7) => new(0, id, new ProcessIdentity(number, BridgeRun.Bridge.StartedAt));

    private static ResultRecord Result(Guid id, bool effect = true, ErrorCode? error = null) => new(0, id, false, effect, error, 1);

    private static ClosedRecord Closed(Guid id, ErrorCode? error = null) => new(0, id, true, true, error, 1);

    private static ProofRecord Proof(Guid id) => new(0, id, true, false, ErrorCode.OutcomeUnknown, 2);

    private static EffectRecord Effect(Guid id) => new(0, id, true, true, ErrorCode.OutcomeUnknown, 3);

    [Fact]
    public async Task AllowedOrdersAreRead()
    {
        await AssertReadAsync(null, Setup());
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Process(A), Process(A, 8));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Result(A), Process(A));
        await AssertReadAsync(null, Setup(), Intent(A), Process(A), Result(A), Closed(A));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Process(A), Result(A), Closed(A), Intent(B));
        await AssertReadAsync(null, Setup(), Intent(A), Result(A, true, ErrorCode.PayloadTooLarge), Closed(A, ErrorCode.PayloadTooLarge));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Process(A), Result(A), Proof(A));
        await AssertReadAsync(null, Setup(), Intent(A), Process(A), Proof(A), Effect(A));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Process(A), Proof(A), Effect(A), Intent(B, 3));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(SetupBasis.ReadOnly), Intent(A, effect: EffectClass.HelperDocument));
    }

    [Fact]
    public async Task WithoutASingleSetupAtTheStartNothingIsValid()
    {
        await AssertUnreadableAsync(Setup(), Setup());
        await AssertUnreadableAsync(Intent(A));
        await AssertUnreadableAsync(Setup() with { Generation = 2 });
        await AssertUnreadableAsync(Setup() with { V = 2 });
    }

    [Fact]
    public async Task AnIntentNeedsAFreeSessionAndNewNumbers()
    {
        await AssertUnreadableAsync(Setup(), Intent(A), Intent(B));
        await AssertUnreadableAsync(Setup(), Intent(A, generation: 2));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(A), Intent(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(A), Intent(A) with { RequestId = B });
        await AssertUnreadableAsync(Setup(), Intent(A) with { Bridge = new ProcessIdentity(0, default) });
        await AssertUnreadableAsync(Setup(), Intent(A) with { Bridge = null! });
        await AssertUnreadableAsync(Setup(SetupBasis.ReadOnly), Intent(A, effect: EffectClass.Montage));
        await AssertUnreadableAsync(Setup(SetupBasis.ReadOnly), Intent(A, effect: EffectClass.File));
    }

    [Fact]
    public async Task AProcessBelongsToTheOpenOrderAndHasAValidNumber()
    {
        await AssertUnreadableAsync(Setup(), Process(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(B));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A, 0));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A, -1));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A) with { Process = null! });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Process(A));
    }

    [Fact]
    public async Task AFindingIsStoredOnceAndMatchesItsError()
    {
        await AssertUnreadableAsync(Setup(), Result(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(B));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Result(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A) with { ExecutionEnded = true });
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A) with { Generation = 2 });
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, effect: false));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, true, ErrorCode.VerificationFailed));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, true, ErrorCode.ResultNotAvailable));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Result(A, false, ErrorCode.VerificationFailed));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Result(A, true, ErrorCode.StartForbidden));
    }

    [Fact]
    public async Task OnlyAProvenAndUnchangedFindingCanBeClosed()
    {
        await AssertUnreadableAsync(Setup(), Closed(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Closed(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, false, ErrorCode.OutcomeUnknown), Closed(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, false, ErrorCode.StartForbidden), Closed(A, ErrorCode.StartForbidden));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A, true, ErrorCode.PayloadTooLarge), Closed(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(A) with { EffectProven = false });
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(A) with { ExecutionEnded = false });
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(A) with { Generation = 2 });
        await AssertUnreadableAsync(Setup(), Intent(A), Result(A), Closed(B));
    }

    [Fact]
    public async Task AProofNeedsExactlyOneProcessUnlessTheOrderHasNoEffect()
    {
        foreach (var effect in new[] { EffectClass.HelperDocument, EffectClass.Montage, EffectClass.File })
        {
            await AssertUnreadableAsync(Setup(), Intent(A, effect: effect), Proof(A));
            await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A, effect: effect), Process(A), Proof(A));
            await AssertUnreadableAsync(Setup(), Intent(A, effect: effect), Process(A), Process(A, 8), Proof(A));
        }
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Proof(A));
        await AssertReadAsync(ErrorCode.PredecessorUnresolved, Setup(), Intent(A), Process(A), Proof(A));
        await AssertReadAsync(null, Setup(), Intent(A), Process(A), Process(A, 8), Proof(A), Effect(A));
    }

    [Fact]
    public async Task AProofNeverProvesTheEffect()
    {
        await AssertUnreadableAsync(Setup(), Proof(A));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(B));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A) with { EffectProven = true });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A) with { Error = null });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A) with { Generation = 1 });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A), Proof(A) with { Generation = 3 });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A), Intent(B, 2));
    }

    [Fact]
    public async Task AnEffectNeedsTheProofBeforeIt()
    {
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Effect(A) with { Generation = 2 });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Result(A), Effect(A) with { Generation = 2 });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A), Effect(B));
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A), Effect(A) with { Error = null });
        await AssertUnreadableAsync(Setup(), Intent(A), Process(A), Proof(A), Effect(A) with { Generation = 2 });
    }

    private Task AssertUnreadableAsync(params JournalRecord[] entries) => AssertReadAsync(ErrorCode.JournalUnreadable, entries);

    private async Task AssertReadAsync(ErrorCode? block, params JournalRecord[] entries)
    {
        temp.Dispose();
        FaultyPlatform.Real.CreateFolder(temp.Folders.Setup);
        FaultyPlatform.Real.CreateFolder(temp.Folders.Journal);
        FaultyPlatform.Real.CreateFolder(temp.Folders.Published);
        byte[] hash = JournalLine.InitialHash;
        SetupBasis basis = entries.OfType<SetupRecord>().FirstOrDefault()?.Basis ?? SetupBasis.Proven;
        await File.WriteAllBytesAsync(temp.Folders.ProofFile, JournalLine.Format(Setup(basis) with { Target = temp.Version }, hash));
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i] with { Seq = i + 1 };
            if (entry is SetupRecord setup)
                entry = setup with { Target = temp.Version };
            byte[] line = JournalLine.Format(entry, hash);
            hash = JournalLine.HashOf(line);
            if (entry is OutcomeRecord)
                await File.WriteAllBytesAsync(temp.Folders.PublicationFile(entry.Seq), line);
            else
                await File.AppendAllTextAsync(temp.Folders.JournalFile, System.Text.Encoding.UTF8.GetString(line));
        }

        using var bridge = new BridgeRun(temp.Folders);
        Assert.Equal(block, bridge.Journal.FindBlock());
        if (block == ErrorCode.JournalUnreadable)
            await bridge.AssertNothingRunsAsync(ErrorCode.JournalUnreadable);
    }
}
