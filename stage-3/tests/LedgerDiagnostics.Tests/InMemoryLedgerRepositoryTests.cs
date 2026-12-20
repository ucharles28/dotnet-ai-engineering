using LedgerDiagnostics.McpServer.Data;

namespace LedgerDiagnostics.Tests;

public sealed class InMemoryLedgerRepositoryTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task LookupTransferAsync_MatchesTransferIdAndIdempotencyKey_CaseInsensitively()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);

        var byId = await repo.LookupTransferAsync("nip-20261208-88412");
        var byKey = await repo.LookupTransferAsync("IDEM-77A9C1");

        Assert.NotNull(byId);
        Assert.Equal("HTTP-504", byId.FailureCode);
        Assert.Equal("Unknown", byId.SettlementStatus);

        Assert.NotNull(byKey);
        Assert.Equal("TXN-90127", byKey.TransferId);
        Assert.Equal("Settled", byKey.SettlementStatus);
    }

    [Fact]
    public async Task GetRetryHistoryAsync_ReturnsOrderedAttempts_AndSurfacesPayloadMismatch()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);

        var attempts = await repo.GetRetryHistoryAsync("TXN-90127");

        Assert.Equal(4, attempts.Count);
        Assert.Equal([1, 2, 3, 4], attempts.Select(a => a.AttemptNumber).ToArray());
        Assert.True(attempts[0].PayloadHashMatched);
        Assert.Equal(3, attempts.Count(a => !a.PayloadHashMatched));
    }

    [Fact]
    public async Task GetChannelHealthAsync_FiltersByChannel_OrReturnsAll()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);

        var all = await repo.GetChannelHealthAsync(null);
        var single = await repo.GetChannelHealthAsync("nip-outward");
        var missing = await repo.GetChannelHealthAsync("UnknownChannel");

        Assert.Equal(4, all.Count);
        Assert.Single(single);
        Assert.Equal("Degraded", single[0].Status);
        Assert.Empty(missing);
    }

    [Fact]
    public async Task ListPendingSuspenseTransfersAsync_FiltersByAgeChannelAndLimit_OrderedOldestFirst()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);

        var allSuspense = await repo.ListPendingSuspenseTransfersAsync(minAgeMinutes: 15, channel: null, limit: 10);
        var nipOnly = await repo.ListPendingSuspenseTransfersAsync(minAgeMinutes: 60, channel: "NIP-Outward", limit: 10);
        var capped = await repo.ListPendingSuspenseTransfersAsync(minAgeMinutes: 0, channel: null, limit: 1);

        Assert.Equal(3, allSuspense.Count);
        Assert.Equal(
            ["NIP-20261208-91005", "NIP-20261208-88412", "TXN-77204"],
            allSuspense.Select(t => t.TransferId).ToArray());

        Assert.Single(nipOnly);
        Assert.Equal("NIP-20261208-91005", nipOnly[0].TransferId);

        Assert.Single(capped);
        Assert.Equal("NIP-20261208-91005", capped[0].TransferId);
    }
}
