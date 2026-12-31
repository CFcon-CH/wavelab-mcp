using WaveLab.Mcp.TestDoubles.Fakes;
using WaveLab.Mcp.Transport.Identity;

namespace WaveLab.Mcp.Transport.Tests.Identity;

public sealed class TicketStoreTests
{
    [Fact]
    public void TicketIsSingleUseEvenWhenCopiesAreRedeemedConcurrently()
    {
        using var store = new TicketStore(new ManualClock());
        byte[] ticket = Assert.IsType<byte[]>(store.Issue());
        Assert.Equal(32, ticket.Length);
        Assert.False(ticket.AsSpan().SequenceEqual(Assert.IsType<byte[]>(store.Issue())));
        var results = new bool[16];
        Parallel.For(0, results.Length, i => results[i] = store.Consume(ticket));
        Assert.Single(results, success => success);
    }

    [Fact]
    public void UnknownMalformedAndExpiredTicketsAreRejected()
    {
        var clock = new ManualClock();
        using var store = new TicketStore(clock);
        byte[] ticket = Assert.IsType<byte[]>(store.Issue());
        byte[] wrong = (byte[])ticket.Clone();
        wrong[0] ^= 1;
        Assert.False(store.Consume(wrong));
        Assert.False(store.Consume([]));
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.False(store.Consume(ticket));
        Assert.False(store.Consume(ticket));
    }

    [Fact]
    public void CapacityIsBoundedAndExpiredEntriesFreeSpace()
    {
        var clock = new ManualClock();
        using var store = new TicketStore(clock);
        for (int i = 0; i < 64; i++)
            Assert.NotNull(store.Issue());
        Assert.Null(store.Issue());
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.NotNull(store.Issue());
    }

    [Fact]
    public void DisposingRevokesTicketsAndStopsIssuance()
    {
        using var store = new TicketStore(new ManualClock());
        byte[] ticket = Assert.IsType<byte[]>(store.Issue());
        store.Dispose();
        Assert.Null(store.Issue());
        Assert.False(store.Consume(ticket));
    }
}
