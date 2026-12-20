using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Domain;
using ModelContextProtocol.Server;

namespace LedgerDiagnostics.McpServer.Tools;

[McpServerToolType]
public sealed partial class LedgerDiagnosticTools(
    ILedgerDiagnosticsRepository repository,
    ILogger<LedgerDiagnosticTools> logger)
{
    private const int MaxIdLength = 80;
    private const int MaxChannelLength = 40;
    private const int MaxMinAgeMinutes = 10_080;
    private const int MaxLimit = 50;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [McpServerTool(Name = "lookup_transfer_status", ReadOnly = true, Destructive = false, Idempotent = true)]
    [Description("Look up a core banking transfer's ledger state, upstream settlement status, masked accounts, and failure reason by transferId or idempotencyKey.")]
    public async Task<string> LookupTransferStatusAsync(
        [Description("Transfer reference ID (e.g., NIP-20261208-88412) or idempotency key (e.g., idem-77a9c1).")]
        string transferIdOrIdempotencyKey,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateIdentifier(transferIdOrIdempotencyKey, nameof(transferIdOrIdempotencyKey));
        if (validationError is not null)
        {
            return Serialize(new TransferLookupResult(
                Valid: false,
                Found: false,
                Query: transferIdOrIdempotencyKey ?? string.Empty,
                Backend: repository.BackendName,
                Transfer: null,
                Guidance: null,
                Error: validationError));
        }

        var normalized = transferIdOrIdempotencyKey.Trim();
        var transfer = await repository.LookupTransferAsync(normalized, cancellationToken);
        logger.LogInformation(
            "MCP lookup_transfer_status executed for {Query} (found={Found}, backend={Backend})",
            normalized,
            transfer is not null,
            repository.BackendName);

        if (transfer is null)
        {
            return Serialize(new TransferLookupResult(
                Valid: true,
                Found: false,
                Query: normalized,
                Backend: repository.BackendName,
                Transfer: null,
                Guidance: "No matching transfer found. Verify the transfer ID or idempotency key and retry."));
        }

        var guidance = SeedLedgerData.IsPendingSuspense(transfer)
            ? SeedLedgerData.GetRecommendedCheck(transfer)
            : transfer.SettlementStatus.Equals("Settled", StringComparison.OrdinalIgnoreCase)
                ? "Transfer is already debited and settled. Do not trigger a reversal or retry."
                : "Review retry history before flagging this transfer for retry.";

        return Serialize(new TransferLookupResult(
            Valid: true,
            Found: true,
            Query: normalized,
            Backend: repository.BackendName,
            Transfer: transfer,
            Guidance: guidance));
    }

    [McpServerTool(Name = "get_transfer_retry_history", ReadOnly = true, Destructive = false, Idempotent = true)]
    [Description("Retrieve chronological retry attempts for a transfer, including HTTP/ISO response codes, latency, and SHA-256 payload hash match status.")]
    public async Task<string> GetTransferRetryHistoryAsync(
        [Description("Transfer reference ID (e.g., TXN-90127) or idempotency key.")]
        string transferId,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateIdentifier(transferId, nameof(transferId));
        if (validationError is not null)
        {
            return Serialize(new RetryHistoryResult(
                Valid: false,
                Found: false,
                TransferId: transferId ?? string.Empty,
                Backend: repository.BackendName,
                AttemptCount: 0,
                PayloadMismatchCount: 0,
                Attempts: [],
                Guidance: null,
                Error: validationError));
        }

        var normalized = transferId.Trim();
        var attempts = await repository.GetRetryHistoryAsync(normalized, cancellationToken);
        var mismatchCount = attempts.Count(a => !a.PayloadHashMatched);

        logger.LogInformation(
            "MCP get_transfer_retry_history executed for {TransferId} (attempts={Count}, mismatches={Mismatches})",
            normalized,
            attempts.Count,
            mismatchCount);

        if (attempts.Count == 0)
        {
            return Serialize(new RetryHistoryResult(
                Valid: true,
                Found: false,
                TransferId: normalized,
                Backend: repository.BackendName,
                AttemptCount: 0,
                PayloadMismatchCount: 0,
                Attempts: [],
                Guidance: "No retry attempts recorded for that transfer ID or idempotency key."));
        }

        var guidance = mismatchCount > 0
            ? $"Detected {mismatchCount} payload-hash mismatch rejection(s) (HTTP 409). Do NOT retry blindly; inspect client idempotency key reuse."
            : "All recorded retry attempts matched the original request payload hash.";

        return Serialize(new RetryHistoryResult(
            Valid: true,
            Found: true,
            TransferId: attempts[0].TransferId,
            Backend: repository.BackendName,
            AttemptCount: attempts.Count,
            PayloadMismatchCount: mismatchCount,
            Attempts: attempts,
            Guidance: guidance));
    }

    [McpServerTool(Name = "get_channel_health_summary", ReadOnly = true, Destructive = false, Idempotent = true)]
    [Description("Inspect real-time health metrics (success rate, error rate, P95 latency, open timeouts, and degraded-channel alerts) across payment channels.")]
    public async Task<string> GetChannelHealthSummaryAsync(
        [Description("Optional channel name filter (e.g., NIP-Outward, POS-Acquiring, MobileBanking, CoreLedger). Leave blank for all channels.")]
        string? channel = null,
        CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(channel) ? null : channel.Trim();
        if (filter is not null)
        {
            var validationError = ValidateChannel(filter);
            if (validationError is not null)
            {
                return Serialize(new ChannelHealthResult(
                    Valid: false,
                    Backend: repository.BackendName,
                    FilterChannel: filter,
                    ChannelCount: 0,
                    Channels: [],
                    Error: validationError));
            }
        }

        var channels = await repository.GetChannelHealthAsync(filter, cancellationToken);
        logger.LogInformation(
            "MCP get_channel_health_summary executed (filter={Filter}, count={Count})",
            filter ?? "ALL",
            channels.Count);

        var guidance = channels.Count == 0
            ? $"No health snapshot found for channel '{filter}'. Known channels include NIP-Outward, POS-Acquiring, MobileBanking, and CoreLedger."
            : channels.Any(c => !c.Status.Equals("Healthy", StringComparison.OrdinalIgnoreCase))
                ? "One or more payment channels are currently degraded. Verify upstream gateway status before retrying queued items."
                : "All returned channels are operating within nominal SLO thresholds.";

        return Serialize(new ChannelHealthResult(
            Valid: true,
            Backend: repository.BackendName,
            FilterChannel: filter,
            ChannelCount: channels.Count,
            Channels: channels,
            Guidance: guidance));
    }

    [McpServerTool(Name = "list_pending_suspense_transfers", ReadOnly = true, Destructive = false, Idempotent = true)]
    [Description("List unconfirmed, delayed, memo-hold, or suspense-pending transfers older than minAgeMinutes that require TSQ or EOD reconciliation.")]
    public async Task<string> ListPendingSuspenseTransfersAsync(
        [Description("Minimum transfer age in minutes (0 to 10080). Defaults to 15.")]
        int minAgeMinutes = 15,
        [Description("Optional channel filter (e.g., NIP-Outward, POS-Acquiring).")]
        string? channel = null,
        [Description("Maximum number of rows to return (1 to 50). Defaults to 20.")]
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var filter = string.IsNullOrWhiteSpace(channel) ? null : channel.Trim();
        if (filter is not null)
        {
            var validationError = ValidateChannel(filter);
            if (validationError is not null)
            {
                return Serialize(new PendingSuspenseResult(
                    Valid: false,
                    Backend: repository.BackendName,
                    MinAgeMinutes: minAgeMinutes,
                    FilterChannel: filter,
                    Limit: limit,
                    TotalReturned: 0,
                    Transfers: [],
                    Error: validationError));
            }
        }

        var clampedMinAge = Math.Clamp(minAgeMinutes, 0, MaxMinAgeMinutes);
        var clampedLimit = Math.Clamp(limit, 1, MaxLimit);

        var transfers = await repository.ListPendingSuspenseTransfersAsync(
            clampedMinAge,
            filter,
            clampedLimit,
            cancellationToken);

        logger.LogInformation(
            "MCP list_pending_suspense_transfers executed (minAge={MinAge}, channel={Channel}, returned={Count})",
            clampedMinAge,
            filter ?? "ALL",
            transfers.Count);

        return Serialize(new PendingSuspenseResult(
            Valid: true,
            Backend: repository.BackendName,
            MinAgeMinutes: clampedMinAge,
            FilterChannel: filter,
            Limit: clampedLimit,
            TotalReturned: transfers.Count,
            Transfers: transfers));
    }

    private static string? ValidateIdentifier(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return $"{paramName} must not be empty.";
        }

        var trimmed = value.Trim();
        if (trimmed.Length > MaxIdLength)
        {
            return $"{paramName} exceeds the maximum length of {MaxIdLength} characters.";
        }

        if (!IdentifierRegex().IsMatch(trimmed))
        {
            return $"{paramName} contains invalid characters. Only letters, digits, '.', '_', ':', and '-' are permitted.";
        }

        return null;
    }

    private static string? ValidateChannel(string channel)
    {
        if (channel.Length > MaxChannelLength)
        {
            return $"channel exceeds the maximum length of {MaxChannelLength} characters.";
        }

        if (!ChannelRegex().IsMatch(channel))
        {
            return "channel contains invalid characters. Only letters, digits, '_' and '-' are permitted.";
        }

        return null;
    }

    private static string Serialize<T>(T value) =>
        JsonSerializer.Serialize(value, SerializerOptions);

    [GeneratedRegex(@"^[A-Za-z0-9._:-]+$", RegexOptions.Compiled)]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+$", RegexOptions.Compiled)]
    private static partial Regex ChannelRegex();
}
