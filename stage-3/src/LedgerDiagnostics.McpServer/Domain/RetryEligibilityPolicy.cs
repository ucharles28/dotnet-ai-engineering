using System.Security.Cryptography;
using System.Text;

namespace LedgerDiagnostics.McpServer.Domain;

public static class RetryEligibilityPolicy
{
    public static (bool Eligible, string? BlockingReason) Evaluate(
        TransferStatusRecord transfer,
        IReadOnlyList<TransferRetryAttemptRecord> retryHistory,
        bool tsqConfirmedUnsettled)
    {
        if (transfer.SettlementStatus.Equals("Settled", StringComparison.OrdinalIgnoreCase) ||
            transfer.LedgerStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return (
                false,
                $"Transfer '{transfer.TransferId}' is already {transfer.LedgerStatus}/{transfer.SettlementStatus}. Retrying risks double-debiting.");
        }

        if (retryHistory.Any(a => !a.PayloadHashMatched))
        {
            return (
                false,
                $"Transfer '{transfer.TransferId}' has HTTP 409 payload-hash mismatch rejections in its retry history. Fix client idempotency key reuse instead of retrying.");
        }

        if (transfer.LedgerStatus.Equals("Debited", StringComparison.OrdinalIgnoreCase) &&
            transfer.SettlementStatus.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
            !tsqConfirmedUnsettled)
        {
            return (
                false,
                $"Transfer '{transfer.TransferId}' is Debited with Unknown upstream settlement ({transfer.FailureCode ?? "timeout"}). Run TSQ first and re-submit with tsqConfirmedUnsettled=true only after confirming it is unsettled.");
        }

        if (transfer.RetryFlagged)
        {
            return (
                false,
                $"Transfer '{transfer.TransferId}' is already flagged for retry under ticket '{transfer.RetryTicketId ?? "unknown"}'.");
        }

        return (true, null);
    }

    public static string ComputeRequestFingerprint(
        string transferId,
        string reason,
        string requestedBy,
        bool tsqConfirmedUnsettled)
    {
        var canonical = string.Join(
            '|',
            transferId.Trim().ToUpperInvariant(),
            reason.Trim(),
            requestedBy.Trim().ToLowerInvariant(),
            tsqConfirmedUnsettled ? "1" : "0");

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(bytes);
    }
}
