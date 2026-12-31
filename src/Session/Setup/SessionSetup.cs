using WaveLab.Mcp.Contracts.Ports;
using WaveLab.Mcp.Session.Journal;
using WaveLab.Mcp.Session.Ownership;

namespace WaveLab.Mcp.Session.Setup;

/// <summary>
/// The only place that creates a journal. Repeated setup, update and repair take the same way, so they never replace a
/// journal and never lift a block. A running bridge reads the result only after its restart.
/// </summary>
public sealed class SessionSetup(ISessionOwnership ownership, SessionFolders folders, IHostPlatform platform, TimeProvider clock)
{
    private readonly Publication publication = new(platform, clock);

    public Task<SetupOutcome> InstallAsync(IFirstInstallationProof proof) =>
        RunAsync(SetupBasis.Proven, () => RefuseWithoutProofAsync(proof));

    /// <summary>
    /// A confirmation is no proof. It allows reading only and can never become more. Decided for Windows only, so the app
    /// must not offer it on macOS.
    /// </summary>
    public Task<SetupOutcome> AllowReadingAsync(ISurroundingsCheck surroundings, IReadConfirmation confirmation) =>
        RunAsync(SetupBasis.ReadOnly, () => RefuseReadingAsync(surroundings, confirmation));

    private static async Task<SetupOutcome?> RefuseWithoutProofAsync(IFirstInstallationProof proof) =>
        await proof.ProveAsync() ? null : SetupOutcome.NotProven;

    private static async Task<SetupOutcome?> RefuseReadingAsync(ISurroundingsCheck surroundings, IReadConfirmation confirmation)
    {
        if (!await surroundings.AreClearAsync())
            return SetupOutcome.SurroundingsNotClear;
        if (!await confirmation.AskAsync())
            return SetupOutcome.Declined;
        return await surroundings.AreClearAsync() ? null : SetupOutcome.SurroundingsNotClear;
    }

    /// <summary><paramref name="refuse"/> returns null if the setup may go on.</summary>
    private async Task<SetupOutcome> RunAsync(SetupBasis basis, Func<Task<SetupOutcome?>> refuse)
    {
        // Ownership is per login session, the files are per user. So the setup needs its own lock before the first look.
        using var setupLock = TryLock();
        if (setupLock is null)
            return SetupOutcome.NotAcquired;
        if (!IsEmpty())
            return SetupOutcome.NotEmpty;
        if (await refuse() is { } refusal)
            return refusal;
        return IsEmpty() ? Write(basis) : SetupOutcome.NotEmpty;
    }

    private FileStream? TryLock()
    {
        if (!ownership.IsHeld)
            return null;
        try
        {
            platform.CreateFolder(folders.Setup);
            platform.CreateFolder(folders.Journal);
            return SessionFolders.IsTrusted(platform, folders.Setup) && SessionFolders.IsTrusted(platform, folders.Journal)
                ? platform.Open(folders.SetupLock, FileMode.OpenOrCreate) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool IsEmpty()
    {
        try
        {
            return Holds(folders.Setup, SessionFolders.SetupLockName) && Holds(folders.Journal, SessionFolders.OwnershipName);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Nothing but the one name that is no trace of an earlier use.</summary>
    private static bool Holds(string folder, string allowed) =>
        Directory.EnumerateFileSystemEntries(folder).All(entry => Path.GetFileName(entry) == allowed);

    private SetupOutcome Write(SetupBasis basis)
    {
        var entry = new SetupRecord(1, Guid.NewGuid(), folders.TargetVersion, basis, SetupRecord.FirstGeneration);
        byte[] line = JournalLine.Format(entry, JournalLine.InitialHash);
        string proof = SessionFolders.SetupTemp(folders.Setup, entry.Installation);
        string journal = SessionFolders.SetupTemp(folders.Journal, entry.Installation);
        if (!publication.Prepare(proof, line, FileMode.CreateNew) || !publication.Prepare(journal, line, FileMode.CreateNew)
            || !TryCreatePublished())
            return SetupOutcome.Incomplete;
        var proofStored = publication.Commit(proof, folders.ProofFile, line);
        // After any failure nothing more is written. A proof without a journal keeps the session blocked.
        if (proofStored != PublicationOutcome.Published)
            return SetupOutcome.Incomplete;
        return publication.Commit(journal, folders.JournalFile, line) switch
        {
            PublicationOutcome.Unknown => SetupOutcome.Unknown,
            PublicationOutcome.NotPublished => SetupOutcome.Incomplete,
            _ => SetupOutcome.Completed,
        };
    }

    private bool TryCreatePublished()
    {
        try
        {
            platform.CreateFolder(folders.Published);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
