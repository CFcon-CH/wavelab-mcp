using System.Security.Cryptography;

namespace WaveLab.Mcp.Transport.Identity;

/// <summary>Side channel for OS-proven local identity; cannot receive application messages.</summary>
public abstract class LocalIdentityChannel
{
    private protected static bool TryAuthorizeRequest(Func<bool> identify, byte kind)
    {
        try
        {
            return identify() && kind <= 1;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public const int PinBytes = 32;

    /// <summary>Null means no complete proof; an explicit refusal throws <see cref="UnauthorizedAccessException"/>.</summary>
    public abstract ValueTask<LocalIdentityProof?> ReadAsync(bool requestTicket, CancellationToken cancellationToken);

    public abstract ValueTask<IAsyncDisposable> OpenIssuerAsync(byte[] pin, TicketStore tickets, CancellationToken cancellationToken);

    public static bool AllowsWindows(string user, string logon, string? peerUser, string? peerLogon,
        int integrity, bool appContainer, bool restricted) =>
        StringComparer.Ordinal.Equals(user, peerUser) &&
        StringComparer.Ordinal.Equals(logon, peerLogon) &&
        integrity >= 0x2000 && !appContainer && !restricted;

    public static bool AllowsMac(uint uid, uint session, uint peerUid, uint peerSession, bool stableToken) =>
        uid == peerUid && session is not (0 or uint.MaxValue) && session == peerSession && stableToken;
}

/// <summary>Each proof is used for one attempt. The caller owns and clears the ticket buffer.</summary>
public sealed class LocalIdentityProof(byte[] pin, byte[]? ticket) : IDisposable
{
    public byte[] Pin { get; } = pin;
    public byte[]? Ticket { get; } = ticket;

    public void Dispose()
    {
        if (Ticket is not null)
            CryptographicOperations.ZeroMemory(Ticket);
    }
}
