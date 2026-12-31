using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Messages;

namespace WaveLab.Mcp.Transport.Identity;

/// <summary>Bounded, in-memory inventory for one bridge lifetime.</summary>
public sealed class TicketStore(TimeProvider clock) : IDisposable
{
    public const int TicketBytes = 32;
    private const int Capacity = 64;
    private readonly Lock gate = new();
    private readonly List<Entry> issued = [];
    private bool disposed;

    public byte[]? Issue()
    {
        lock (gate)
        {
            if (disposed)
                return null;
            long now = clock.GetTimestamp();
            Prune(now);
            if (issued.Count == Capacity)
                return null;
            byte[] ticket = RandomNumberGenerator.GetBytes(TicketBytes);
            issued.Add(new Entry(SHA256.HashData(ticket), now));
            return ticket;
        }
    }

    public bool Consume(byte[] ticket)
    {
        if (ticket.Length != TicketBytes)
            return false;
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(ticket, digest);
        lock (gate)
        {
            Prune(clock.GetTimestamp());
            for (int i = 0; i < issued.Count; i++)
            {
                if (!CryptographicOperations.FixedTimeEquals(digest, issued[i].Digest))
                    continue;
                Remove(i);
                return true;
            }
            return false;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            foreach (Entry entry in issued)
                CryptographicOperations.ZeroMemory(entry.Digest);
            issued.Clear();
        }
    }

    private void Prune(long now)
    {
        for (int i = issued.Count - 1; i >= 0; i--)
        {
            if (clock.GetElapsedTime(issued[i].IssuedAt, now) >= ReconnectPolicy.AttemptLimit)
                Remove(i);
        }
    }

    private void Remove(int index)
    {
        CryptographicOperations.ZeroMemory(issued[index].Digest);
        issued.RemoveAt(index);
    }

    private sealed record Entry(byte[] Digest, long IssuedAt);
}
