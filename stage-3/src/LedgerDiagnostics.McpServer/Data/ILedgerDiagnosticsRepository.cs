using LedgerDiagnostics.McpServer.Domain;

namespace LedgerDiagnostics.McpServer.Data;

public interface ILedgerDiagnosticsRepository
{
    string BackendName { get; }

    Task EnsureInitializedAsync(CancellationToken cancellationToken = default);

    Task<TransferStatusRecord?> LookupTransferAsync(
        string transferIdOrIdempotencyKey,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransferRetryAttemptRecord>> GetRetryHistoryAsync(
        string transferId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChannelHealthRecord>> GetChannelHealthAsync(
        string? channel,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PendingSuspenseTransferRecord>> ListPendingSuspenseTransfersAsync(
        int minAgeMinutes,
        string? channel,
        int limit,
        CancellationToken cancellationToken = default);

    Task<LedgerStats> GetStatsAsync(CancellationToken cancellationToken = default);

    Task<RetryFlagRecord?> GetRetryFlagByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<CreateRetryFlagResult> FlagTransferForRetryAsync(
        string transferId,
        string idempotencyKey,
        string requestFingerprint,
        string reason,
        string requestedBy,
        string confirmationMethod,
        string? approverNote,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RetryFlagRecord>> ListRetryFlagsAsync(CancellationToken cancellationToken = default);
}
