using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Domain;
using ModelContextProtocol.Server;
using McpProtocolServer = ModelContextProtocol.Server.McpServer;

namespace LedgerDiagnostics.McpServer.Tools;

[McpServerToolType]
public sealed partial class LedgerRemediationTools(
    ILedgerDiagnosticsRepository repository,
    IRetryConfirmationGate confirmationGate,
    ILogger<LedgerRemediationTools> logger)
{
    private const int MaxIdLength = 80;
    private const int MinReasonLength = 10;
    private const int MaxReasonLength = 400;
    private const int MinRequestedByLength = 2;
    private const int MaxRequestedByLength = 80;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [McpServerTool(Name = "flag_transfer_for_retry", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Confirmation-gated write tool that flags an eligible failed/timeout transfer for idempotent retry after eligibility checks, idempotency verification, and human confirmation (MCP Elicitation or explicit fallback confirmation code).")]
    public async Task<string> FlagTransferForRetryAsync(
        McpProtocolServer? server,
        [Description("Transfer ID to flag for retry (e.g., TXN-99410 or NIP-20261208-88412).")]
        string transferId,
        [Description("Caller-generated idempotency key for this retry request (e.g., retry-txn-99410-001).")]
        string idempotencyKey,
        [Description("Operational justification for retrying (10 to 400 characters).")]
        string reason,
        [Description("Operator or agent identity requesting the retry (2 to 80 characters).")]
        string requestedBy,
        [Description("Set true only after confirming TSQ returned unsettled for a Debited transfer with Unknown settlement (e.g., HTTP-504).")]
        bool tsqConfirmedUnsettled = false,
        [Description("Fallback explicit confirmation flag when the MCP client does not support Elicitation.")]
        bool explicitHumanConfirmed = false,
        [Description("Fallback confirmation code 'CONFIRM-{TRANSFER_ID}' when the MCP client does not support Elicitation.")]
        string? confirmationCode = null,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateInputs(transferId, idempotencyKey, reason, requestedBy);
        if (validationError is not null)
        {
            return Serialize(new FlagTransferForRetryResult(
                Valid: false,
                Status: "ValidationError",
                TransferId: transferId ?? string.Empty,
                IdempotencyKey: idempotencyKey ?? string.Empty,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: null,
                Message: null,
                Error: validationError));
        }

        var normalizedTransferId = transferId.Trim();
        var normalizedKey = idempotencyKey.Trim();
        var normalizedReason = reason.Trim();
        var normalizedRequester = requestedBy.Trim();

        var fingerprint = RetryEligibilityPolicy.ComputeRequestFingerprint(
            normalizedTransferId,
            normalizedReason,
            normalizedRequester,
            tsqConfirmedUnsettled);

        var existingByKey = await repository.GetRetryFlagByIdempotencyKeyAsync(normalizedKey, cancellationToken);
        if (existingByKey is not null)
        {
            if (string.Equals(existingByKey.RequestFingerprint, fingerprint, StringComparison.Ordinal))
            {
                logger.LogInformation(
                    "MCP flag_transfer_for_retry idempotent replay for key {IdempotencyKey} (ticket={TicketId})",
                    normalizedKey,
                    existingByKey.TicketId);

                return Serialize(new FlagTransferForRetryResult(
                    Valid: true,
                    Status: RetryFlagStoreOutcome.IdempotentReplay,
                    TransferId: existingByKey.TransferId,
                    IdempotencyKey: normalizedKey,
                    Backend: repository.BackendName,
                    RetryFlag: existingByKey,
                    ConfirmationMethod: existingByKey.ConfirmationMethod,
                    Message: $"Idempotent replay: returning existing retry ticket '{existingByKey.TicketId}'."));
            }

            logger.LogWarning(
                "MCP flag_transfer_for_retry idempotency conflict for key {IdempotencyKey}",
                normalizedKey);

            return Serialize(new FlagTransferForRetryResult(
                Valid: true,
                Status: RetryFlagStoreOutcome.IdempotencyConflict,
                TransferId: normalizedTransferId,
                IdempotencyKey: normalizedKey,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: null,
                Message: $"Idempotency key '{normalizedKey}' was already used with different request parameters (ticket '{existingByKey.TicketId}')."));
        }

        var transfer = await repository.LookupTransferAsync(normalizedTransferId, cancellationToken);
        if (transfer is null)
        {
            return Serialize(new FlagTransferForRetryResult(
                Valid: true,
                Status: RetryFlagStoreOutcome.NotFound,
                TransferId: normalizedTransferId,
                IdempotencyKey: normalizedKey,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: null,
                Message: $"No transfer found with ID '{normalizedTransferId}'."));
        }

        if (transfer.RetryFlagged)
        {
            return Serialize(new FlagTransferForRetryResult(
                Valid: true,
                Status: RetryFlagStoreOutcome.AlreadyFlagged,
                TransferId: transfer.TransferId,
                IdempotencyKey: normalizedKey,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: null,
                Message: $"Transfer '{transfer.TransferId}' is already flagged for retry under ticket '{transfer.RetryTicketId ?? "unknown"}'."));
        }

        var retryHistory = await repository.GetRetryHistoryAsync(transfer.TransferId, cancellationToken);
        var (eligible, blockingReason) = RetryEligibilityPolicy.Evaluate(
            transfer,
            retryHistory,
            tsqConfirmedUnsettled);

        if (!eligible)
        {
            logger.LogInformation(
                "MCP flag_transfer_for_retry blocked as ineligible for {TransferId}: {Reason}",
                transfer.TransferId,
                blockingReason);

            return Serialize(new FlagTransferForRetryResult(
                Valid: true,
                Status: "Ineligible",
                TransferId: transfer.TransferId,
                IdempotencyKey: normalizedKey,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: null,
                Message: blockingReason));
        }

        var confirmation = await confirmationGate.ConfirmAsync(
            server,
            new RetryConfirmationRequest(
                Transfer: transfer,
                IdempotencyKey: normalizedKey,
                Reason: normalizedReason,
                RequestedBy: normalizedRequester,
                ExplicitHumanConfirmed: explicitHumanConfirmed,
                ConfirmationCode: confirmationCode),
            cancellationToken);

        if (!confirmation.Approved)
        {
            logger.LogInformation(
                "MCP flag_transfer_for_retry awaiting/declined confirmation for {TransferId} (status={Status})",
                transfer.TransferId,
                confirmation.Status);

            return Serialize(new FlagTransferForRetryResult(
                Valid: true,
                Status: confirmation.Status,
                TransferId: transfer.TransferId,
                IdempotencyKey: normalizedKey,
                Backend: repository.BackendName,
                RetryFlag: null,
                ConfirmationMethod: confirmation.ConfirmationMethod,
                Message: confirmation.Message));
        }

        var storeResult = await repository.FlagTransferForRetryAsync(
            transfer.TransferId,
            normalizedKey,
            fingerprint,
            normalizedReason,
            normalizedRequester,
            confirmation.ConfirmationMethod,
            confirmation.ApproverNote,
            cancellationToken);

        var finalStatus = storeResult.Outcome == RetryFlagStoreOutcome.Created
            ? "Flagged"
            : storeResult.Outcome;

        logger.LogInformation(
            "MCP flag_transfer_for_retry finished for {TransferId} (status={Status}, ticket={TicketId}, method={Method})",
            transfer.TransferId,
            finalStatus,
            storeResult.Flag?.TicketId ?? storeResult.ExistingTicketId,
            confirmation.ConfirmationMethod);

        return Serialize(new FlagTransferForRetryResult(
            Valid: true,
            Status: finalStatus,
            TransferId: transfer.TransferId,
            IdempotencyKey: normalizedKey,
            Backend: repository.BackendName,
            RetryFlag: storeResult.Flag,
            ConfirmationMethod: confirmation.ConfirmationMethod,
            Message: storeResult.Message));
    }

    [McpServerTool(Name = "list_retry_flags", ReadOnly = true, Destructive = false, Idempotent = true)]
    [Description("List all audit-logged retry flag tickets created via flag_transfer_for_retry.")]
    public async Task<string> ListRetryFlagsAsync(CancellationToken cancellationToken = default)
    {
        var flags = await repository.ListRetryFlagsAsync(cancellationToken);
        logger.LogInformation("MCP list_retry_flags executed (count={Count})", flags.Count);

        return Serialize(new RetryFlagsListResult(
            Valid: true,
            Backend: repository.BackendName,
            TotalFlags: flags.Count,
            Flags: flags));
    }

    private static string? ValidateInputs(
        string? transferId,
        string? idempotencyKey,
        string? reason,
        string? requestedBy)
    {
        if (string.IsNullOrWhiteSpace(transferId) ||
            transferId.Trim().Length > MaxIdLength ||
            !IdentifierRegex().IsMatch(transferId.Trim()))
        {
            return $"transferId is required (max {MaxIdLength} chars, letters/digits/'.'/'_'/':'/'-' only).";
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) ||
            idempotencyKey.Trim().Length > MaxIdLength ||
            !IdentifierRegex().IsMatch(idempotencyKey.Trim()))
        {
            return $"idempotencyKey is required (max {MaxIdLength} chars, letters/digits/'.'/'_'/':'/'-' only).";
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < MinReasonLength || trimmedReason.Length > MaxReasonLength)
        {
            return $"reason must be between {MinReasonLength} and {MaxReasonLength} characters.";
        }

        var trimmedRequester = requestedBy?.Trim() ?? string.Empty;
        if (trimmedRequester.Length < MinRequestedByLength || trimmedRequester.Length > MaxRequestedByLength)
        {
            return $"requestedBy must be between {MinRequestedByLength} and {MaxRequestedByLength} characters.";
        }

        return null;
    }

    private static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, SerializerOptions);

    [GeneratedRegex(@"^[A-Za-z0-9._:-]+$", RegexOptions.Compiled)]
    private static partial Regex IdentifierRegex();
}
