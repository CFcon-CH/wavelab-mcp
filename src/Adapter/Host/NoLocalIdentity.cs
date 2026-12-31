using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Adapter.Host;

/// <summary>For platforms without a local proof of identity. No connection is ever admitted there.</summary>
internal sealed class NoLocalIdentity : LocalIdentityChannel
{
    public override ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken) =>
        ValueTask.FromResult<LocalIdentityProof?>(null);

    public override ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken) =>
        throw new NotSupportedException("The adapter never issues tickets.");
}
