namespace LedgerDiagnostics.McpServer.Domain;

public sealed record TransferStatusRecord(
    string TransferId,
    string IdempotencyKey,
    string Channel,
    string InstitutionType,
    decimal Amount,
    string Currency,
    string SourceAccountMasked,
    string BeneficiaryAccountMasked,
    string LedgerStatus,
    string SettlementStatus,
    string? FailureCode,
    string? FailureReason,
    string PayloadHash,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastUpdatedAtUtc,
    bool RetryFlagged,
    string? RetryTicketId);

public sealed record TransferRetryAttemptRecord(
    string AttemptId,
    string TransferId,
    int AttemptNumber,
    string IdempotencyKey,
    string PayloadHash,
    bool PayloadHashMatched,
    string ResponseCode,
    string Outcome,
    int LatencyMs,
    DateTimeOffset AttemptedAtUtc,
    string Notes);

public sealed record ChannelHealthRecord(
    string Channel,
    string Status,
    double SuccessRatePercent,
    double ErrorRatePercent,
    int P95LatencyMs,
    int OpenTimeoutCount,
    string? LastIncidentCode,
    string Summary,
    int WindowMinutes,
    DateTimeOffset ObservedAtUtc);

public sealed record PendingSuspenseTransferRecord(
    string TransferId,
    string Channel,
    string InstitutionType,
    decimal Amount,
    string Currency,
    string LedgerStatus,
    string SettlementStatus,
    string? FailureCode,
    int AgeMinutes,
    DateTimeOffset CreatedAtUtc,
    string RecommendedCheck);

public sealed record LedgerStats(
    int TransferCount,
    int RetryAttemptCount,
    int ChannelCount,
    int PendingSuspenseCount,
    int RetryFlagCount);

public sealed record TransferLookupResult(
    bool Valid,
    bool Found,
    string Query,
    string Backend,
    TransferStatusRecord? Transfer,
    string? Guidance,
    string? Error = null);

public sealed record RetryHistoryResult(
    bool Valid,
    bool Found,
    string TransferId,
    string Backend,
    int AttemptCount,
    int PayloadMismatchCount,
    IReadOnlyList<TransferRetryAttemptRecord> Attempts,
    string? Guidance,
    string? Error = null);

public sealed record ChannelHealthResult(
    bool Valid,
    string Backend,
    string? FilterChannel,
    int ChannelCount,
    IReadOnlyList<ChannelHealthRecord> Channels,
    string? Guidance = null,
    string? Error = null);

public sealed record PendingSuspenseResult(
    bool Valid,
    string Backend,
    int MinAgeMinutes,
    string? FilterChannel,
    int Limit,
    int TotalReturned,
    IReadOnlyList<PendingSuspenseTransferRecord> Transfers,
    string? Error = null);

public sealed record ToolValidationError(
    bool Valid,
    string Error);
