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

public sealed record RetryFlagRecord(
    string TicketId,
    string TransferId,
    string IdempotencyKey,
    string RequestFingerprint,
    string Reason,
    string RequestedBy,
    string ConfirmationMethod,
    string? ApproverNote,
    DateTimeOffset CreatedAtUtc);

public static class RetryFlagStoreOutcome
{
    public const string Created = "Created";
    public const string IdempotentReplay = "IdempotentReplay";
    public const string IdempotencyConflict = "IdempotencyConflict";
    public const string AlreadyFlagged = "AlreadyFlagged";
    public const string NotFound = "NotFound";
}

public sealed record CreateRetryFlagResult(
    string Outcome,
    RetryFlagRecord? Flag,
    string? ExistingTicketId,
    string? Message);

public sealed record FlagTransferForRetryResult(
    bool Valid,
    string Status,
    string TransferId,
    string IdempotencyKey,
    string Backend,
    RetryFlagRecord? RetryFlag,
    string? ConfirmationMethod,
    string? Message,
    string? Error = null);

public sealed record RetryFlagsListResult(
    bool Valid,
    string Backend,
    int TotalFlags,
    IReadOnlyList<RetryFlagRecord> Flags);
