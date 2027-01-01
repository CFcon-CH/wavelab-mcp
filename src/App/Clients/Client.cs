namespace WaveLab.Mcp.App.Clients;

/// <summary>
/// One client that gets or loses its entry through its own command. The settings themselves are only read. An entry is added only
/// if its name is proven to be free, and removed only if it is still exactly the one this program had added.
/// </summary>
/// <param name="name">Name of the command and of the proof.</param>
/// <param name="folderVariable">Environment variable that moves the settings.</param>
internal abstract class Client(ClientPlace place, string name, string folderVariable)
{
    public const string Entry = "wavelab";
    private bool started;
    private string? backup;

    public abstract string DisplayName { get; }

    public abstract string Settings { get; }

    public string AddCommand => $"{name} {string.Join(' ', AddArguments[..^1])} \"{place.Adapter}\"";

    public string RemoveCommand => $"{name} {string.Join(' ', RemoveArguments)}";

    /// <summary>Null if the settings are at their usual place.</summary>
    public ClientResult? Redirection => place.Variable(folderVariable) is null ? null : new ClientResult(ClientOutcome.Redirected, folderVariable);

    protected ClientPlace Place => place;

    protected abstract string[] AddArguments { get; }

    protected abstract string[] RemoveArguments { get; }

    /// <summary>A folder with a copy of the settings while it exists.</summary>
    protected string? Copy { get; set; }

    public Task<ClientResult> AddAsync() => GuardAsync(AddAsync, ClientOutcome.Unreadable);

    public async Task<ClientResult> RemoveAsync()
    {
        string? proof;
        try
        {
            proof = place.ReadProof(name);
        }
        catch (Exception)
        {
            return new ClientResult(ClientOutcome.Changed);
        }
        if (proof is null)
            return new ClientResult(ClientOutcome.NoProof);
        return await GuardAsync(command => RemoveAsync(command, proof), ClientOutcome.Changed).ConfigureAwait(false);
    }

    protected abstract Task<ClientResult> AddAsync(string command);

    protected abstract Task<ClientResult> RemoveAsync(string command, string proof);

    /// <summary>Saves a copy of the settings and lets the client change them.</summary>
    protected async Task ChangeAsync(string command, string[] arguments)
    {
        backup = place.BackUp(Settings);
        started = true;
        await place.RunAsync(new CommandCall(command, place.Home, null, arguments)).ConfigureAwait(false);
    }

    /// <summary>After a change the outcome names the copy.</summary>
    protected ClientResult Result(ClientOutcome outcome) => new(outcome, Settings, backup);

    /// <summary>Only for an entry that is confirmed to start this adapter. Until then, also after a break, it counts as foreign.</summary>
    protected void StoreProof(string entry) => place.StoreProof(name, entry);

    protected ClientResult Finish(ClientOutcome outcome)
    {
        place.DeleteProof(name);
        return Result(outcome);
    }

    /// <param name="untouched">Outcome of an error before the first change.</param>
    private async Task<ClientResult> GuardAsync(Func<string, Task<ClientResult>> change, ClientOutcome untouched)
    {
        (started, backup, Copy) = (false, null, null);
        if (Redirection is { } redirection)
            return redirection;
        if (place.Find(name) is not { } command)
            return new ClientResult(ClientOutcome.CommandMissing, name);
        try
        {
            return await change(command).ConfigureAwait(false);
        }
        catch (Exception)
        {
            if (Copy is not null)
                return new ClientResult(ClientOutcome.CopyLeft, Copy);
            return Result(started ? ClientOutcome.Unclear : untouched);
        }
    }
}
