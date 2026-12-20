using LedgerDiagnostics.McpServer.Domain;

namespace LedgerDiagnostics.McpServer.Data;

public sealed class InMemoryLedgerRepository : ILedgerDiagnosticsRepository
{
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Lock _gate = new();
    private readonly List<TransferStatusRecord> _transfers;
    private readonly List<TransferRetryAttemptRecord> _retryAttempts;
    private readonly List<ChannelHealthRecord> _channelHealth;

    public InMemoryLedgerRepository(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        var seed = SeedLedgerData.CreateDefault(_utcNow());
        _transfers = [.. seed.Transfers];
        _retryAttempts = [.. seed.RetryAttempts];
        _channelHealth = [.. seed.ChannelHealth];
    }

    public string BackendName => "InMemory";

    public Task EnsureInitializedAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<TransferStatusRecord?> LookupTransferAsync(
        string transferIdOrIdempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var key = transferIdOrIdempotencyKey.Trim();
        lock (_gate)
        {
            var match = _transfers.FirstOrDefault(t =>
                string.Equals(t.TransferId, key, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(t.IdempotencyKey, key, StringComparison.OrdinalIgnoreCase));

            return Task.FromResult(match);
        }
    }

    public Task<IReadOnlyList<TransferRetryAttemptRecord>> GetRetryHistoryAsync(
        string transferId,
        CancellationToken cancellationToken = default)
    {
        var key = transferId.Trim();
        lock (_gate)
        {
            var resolvedTransferId = _transfers
                .FirstOrDefault(t =>
                    string.Equals(t.TransferId, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.IdempotencyKey, key, StringComparison.OrdinalIgnoreCase))
                ?.TransferId ?? key;

            IReadOnlyList<TransferRetryAttemptRecord> attempts = _retryAttempts
                .Where(a => string.Equals(a.TransferId, resolvedTransferId, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.AttemptNumber)
                .ToArray();

            return Task.FromResult(attempts);
        }
    }

    public Task<IReadOnlyList<ChannelHealthRecord>> GetChannelHealthAsync(
        string? channel,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IEnumerable<ChannelHealthRecord> query = _channelHealth;
            if (!string.IsNullOrWhiteSpace(channel))
            {
                var filter = channel.Trim();
                query = query.Where(c => string.Equals(c.Channel, filter, StringComparison.OrdinalIgnoreCase));
            }

            IReadOnlyList<ChannelHealthRecord> result = query
                .OrderBy(c => c.Channel, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return Task.FromResult(result);
        }
    }

    public Task<IReadOnlyList<PendingSuspenseTransferRecord>> ListPendingSuspenseTransfersAsync(
        int minAgeMinutes,
        string? channel,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var now = _utcNow();
        lock (_gate)
        {
            IEnumerable<TransferStatusRecord> query = _transfers
                .Where(SeedLedgerData.IsPendingSuspense);

            if (!string.IsNullOrWhiteSpace(channel))
            {
                var filter = channel.Trim();
                query = query.Where(t => string.Equals(t.Channel, filter, StringComparison.OrdinalIgnoreCase));
            }

            IReadOnlyList<PendingSuspenseTransferRecord> result = query
                .Select(t => new PendingSuspenseTransferRecord(
                    TransferId: t.TransferId,
                    Channel: t.Channel,
                    InstitutionType: t.InstitutionType,
                    Amount: t.Amount,
                    Currency: t.Currency,
                    LedgerStatus: t.LedgerStatus,
                    SettlementStatus: t.SettlementStatus,
                    FailureCode: t.FailureCode,
                    AgeMinutes: Math.Max(0, (int)Math.Floor((now - t.CreatedAtUtc).TotalMinutes)),
                    CreatedAtUtc: t.CreatedAtUtc,
                    RecommendedCheck: SeedLedgerData.GetRecommendedCheck(t)))
                .Where(t => t.AgeMinutes >= minAgeMinutes)
                .OrderByDescending(t => t.AgeMinutes)
                .ThenBy(t => t.CreatedAtUtc)
                .Take(limit)
                .ToArray();

            return Task.FromResult(result);
        }
    }

    public Task<LedgerStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var stats = new LedgerStats(
                TransferCount: _transfers.Count,
                RetryAttemptCount: _retryAttempts.Count,
                ChannelCount: _channelHealth.Count,
                PendingSuspenseCount: _transfers.Count(SeedLedgerData.IsPendingSuspense),
                RetryFlagCount: _transfers.Count(t => t.RetryFlagged));

            return Task.FromResult(stats);
        }
    }
}
