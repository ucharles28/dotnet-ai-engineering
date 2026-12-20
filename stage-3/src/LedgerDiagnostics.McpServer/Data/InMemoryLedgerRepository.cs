using LedgerDiagnostics.McpServer.Domain;

namespace LedgerDiagnostics.McpServer.Data;

public sealed class InMemoryLedgerRepository : ILedgerDiagnosticsRepository
{
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Lock _gate = new();
    private readonly List<TransferStatusRecord> _transfers;
    private readonly List<TransferRetryAttemptRecord> _retryAttempts;
    private readonly List<ChannelHealthRecord> _channelHealth;
    private readonly List<RetryFlagRecord> _retryFlags = [];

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

    public Task<RetryFlagRecord?> GetRetryFlagByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var key = idempotencyKey.Trim();
        lock (_gate)
        {
            var match = _retryFlags.FirstOrDefault(f =>
                string.Equals(f.IdempotencyKey, key, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(match);
        }
    }

    public Task<CreateRetryFlagResult> FlagTransferForRetryAsync(
        string transferId,
        string idempotencyKey,
        string requestFingerprint,
        string reason,
        string requestedBy,
        string confirmationMethod,
        string? approverNote,
        CancellationToken cancellationToken = default)
    {
        var normalizedTransferId = transferId.Trim();
        var normalizedKey = idempotencyKey.Trim();

        lock (_gate)
        {
            var existingByKey = _retryFlags.FirstOrDefault(f =>
                string.Equals(f.IdempotencyKey, normalizedKey, StringComparison.OrdinalIgnoreCase));

            if (existingByKey is not null)
            {
                if (string.Equals(existingByKey.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
                {
                    return Task.FromResult(new CreateRetryFlagResult(
                        RetryFlagStoreOutcome.IdempotentReplay,
                        existingByKey,
                        existingByKey.TicketId,
                        $"Idempotent replay: returning existing retry ticket '{existingByKey.TicketId}'."));
                }

                return Task.FromResult(new CreateRetryFlagResult(
                    RetryFlagStoreOutcome.IdempotencyConflict,
                    null,
                    existingByKey.TicketId,
                    $"Idempotency key '{normalizedKey}' was already used with different parameters (ticket '{existingByKey.TicketId}')."));
            }

            var transferIndex = _transfers.FindIndex(t =>
                string.Equals(t.TransferId, normalizedTransferId, StringComparison.OrdinalIgnoreCase));

            if (transferIndex < 0)
            {
                return Task.FromResult(new CreateRetryFlagResult(
                    RetryFlagStoreOutcome.NotFound,
                    null,
                    null,
                    $"Transfer '{normalizedTransferId}' was not found."));
            }

            var transfer = _transfers[transferIndex];
            if (transfer.RetryFlagged)
            {
                return Task.FromResult(new CreateRetryFlagResult(
                    RetryFlagStoreOutcome.AlreadyFlagged,
                    null,
                    transfer.RetryTicketId,
                    $"Transfer '{transfer.TransferId}' is already flagged under ticket '{transfer.RetryTicketId ?? "unknown"}'."));
            }

            var now = _utcNow();
            var ticketId = $"RTY-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
            var flag = new RetryFlagRecord(
                TicketId: ticketId,
                TransferId: transfer.TransferId,
                IdempotencyKey: normalizedKey,
                RequestFingerprint: requestFingerprint,
                Reason: reason.Trim(),
                RequestedBy: requestedBy.Trim(),
                ConfirmationMethod: confirmationMethod,
                ApproverNote: string.IsNullOrWhiteSpace(approverNote) ? null : approverNote.Trim(),
                CreatedAtUtc: now);

            _retryFlags.Add(flag);
            _transfers[transferIndex] = transfer with
            {
                RetryFlagged = true,
                RetryTicketId = ticketId,
                LastUpdatedAtUtc = now
            };

            return Task.FromResult(new CreateRetryFlagResult(
                RetryFlagStoreOutcome.Created,
                flag,
                ticketId,
                $"Transfer '{transfer.TransferId}' flagged for idempotent retry under ticket '{ticketId}'."));
        }
    }

    public Task<IReadOnlyList<RetryFlagRecord>> ListRetryFlagsAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IReadOnlyList<RetryFlagRecord> result = _retryFlags
                .OrderByDescending(f => f.CreatedAtUtc)
                .ToArray();
            return Task.FromResult(result);
        }
    }
}
