namespace IncidentAnalyzer.Api.Tools;

public sealed record LedgerTransferRecord(
    string TransferId,
    string ExternalReference,
    string? IdempotencyKey,
    string Channel,
    decimal Amount,
    string Currency,
    string MaskedAccount,
    string LedgerDebitStatus,
    string UpstreamSettlementStatus,
    string ReconciliationNote,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record TransferRetryAttempt(
    int AttemptNumber,
    string Operation,
    string Status,
    string Detail,
    DateTimeOffset TimestampUtc);

public sealed record ChannelHealthSnapshot(
    string Channel,
    string Status,
    double ErrorRatePercent,
    int P95LatencyMs,
    string ActiveAlert);

/// <summary>
/// In-memory synthetic fintech ledger and channel telemetry store used by read-only diagnostic tools.
/// </summary>
public sealed class MockLedgerStore
{
    private readonly IReadOnlyList<LedgerTransferRecord> _transfers =
    [
        new(
            TransferId: "TXN-88412",
            ExternalReference: "NIP-20261208-88412",
            IdempotencyKey: "idem-nip-88412",
            Channel: "NIP-Outward",
            Amount: 245000.00m,
            Currency: "NGN",
            MaskedAccount: "****4821",
            LedgerDebitStatus: "Posted",
            UpstreamSettlementStatus: "ConfirmedCredited",
            ReconciliationNote: "Delayed NIBSS TSQ callback arrived at 10:16:04Z confirming beneficiary credit (sessionId=000014261208101604). Do NOT reverse.",
            CreatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:14:22Z"),
            UpdatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:16:04Z")),
        new(
            TransferId: "TXN-90127",
            ExternalReference: "MOB-20261208-90127",
            IdempotencyKey: "idem-77a9c1",
            Channel: "MobileBanking",
            Amount: 52000.00m,
            Currency: "NGN",
            MaskedAccount: "****1194",
            LedgerDebitStatus: "Posted",
            UpstreamSettlementStatus: "Settled",
            ReconciliationNote: "Original transfer settled cleanly at 10:18:55Z; 4 subsequent client retries reused idem-77a9c1 with different SHA-256 payload hashes and were safely blocked with 409.",
            CreatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:18:55Z"),
            UpdatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:19:03Z")),
        new(
            TransferId: "TXN-77204",
            ExternalReference: "HLD-33910",
            IdempotencyKey: "idem-pos-77204",
            Channel: "POS-Acquiring",
            Amount: 84500.00m,
            Currency: "NGN",
            MaskedAccount: "****9032",
            LedgerDebitStatus: "MemoHoldActive",
            UpstreamSettlementStatus: "Declined_DE39_91",
            ReconciliationNote: "Switch-B declined auth with ISO-8583 DE39=91. Local memo-hold HLD-33910 is still active and has not received an automated reversal confirmation.",
            CreatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:24:37Z"),
            UpdatedAtUtc: DateTimeOffset.Parse("2026-12-08T10:24:42Z"))
    ];

    private readonly IReadOnlyDictionary<string, IReadOnlyList<TransferRetryAttempt>> _retryHistory =
        new Dictionary<string, IReadOnlyList<TransferRetryAttempt>>(StringComparer.OrdinalIgnoreCase)
        {
            ["TXN-88412"] =
            [
                new(1, "FundTransferSingleCredit", "Http504Timeout", "NIBSS gateway timed out at 30012ms.", DateTimeOffset.Parse("2026-12-08T10:14:52Z")),
                new(2, "TransactionStatusQuery", "ConfirmedCredited", "TSQ returned responseCode=00 (Approved/Credited); no reversal needed.", DateTimeOffset.Parse("2026-12-08T10:16:04Z"))
            ],
            ["TXN-90127"] =
            [
                new(1, "TransferExecute", "Settled", "Initial request settled with payload hash e3b0c442.", DateTimeOffset.Parse("2026-12-08T10:18:55Z")),
                new(2, "TransferExecute", "Rejected409", "Duplicate Idempotency-Key with mismatched hash 9f86d081.", DateTimeOffset.Parse("2026-12-08T10:18:58Z")),
                new(3, "TransferExecute", "Rejected409", "Duplicate Idempotency-Key with mismatched hash 9f86d081.", DateTimeOffset.Parse("2026-12-08T10:19:00Z")),
                new(4, "TransferExecute", "Rejected409", "Duplicate Idempotency-Key with mismatched hash 9f86d081.", DateTimeOffset.Parse("2026-12-08T10:19:01Z")),
                new(5, "TransferExecute", "Rejected409", "Duplicate Idempotency-Key with mismatched hash 9f86d081.", DateTimeOffset.Parse("2026-12-08T10:19:03Z"))
            ],
            ["TXN-77204"] =
            [
                new(1, "Iso8583Auth0200", "DeclinedDE39_91", "Switch-B returned DE39=91 in 4210ms; 0 reversal confirmations received for HLD-33910.", DateTimeOffset.Parse("2026-12-08T10:24:42Z"))
            ]
        };

    private readonly IReadOnlyDictionary<string, ChannelHealthSnapshot> _channels =
        new Dictionary<string, ChannelHealthSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            ["NIP-Outward"] = new("NIP-Outward", "Degraded", 14.8, 18400, "Elevated NIBSS gateway 504 rate over the last 15 minutes; TSQ reconciliation lag ~90s."),
            ["MobileBanking"] = new("MobileBanking", "Healthy", 0.4, 310, "No systemic outage; isolated client retry storm detected on 409 idempotency guard."),
            ["POS-Acquiring"] = new("POS-Acquiring", "Degraded", 22.1, 4600, "Switch-B intermittent DE39=91 responses affecting POS authorizations.")
        };

    public LedgerTransferRecord? FindTransfer(string idOrReference)
    {
        if (string.IsNullOrWhiteSpace(idOrReference))
        {
            return null;
        }

        var needle = idOrReference.Trim();
        return _transfers.FirstOrDefault(t =>
            string.Equals(t.TransferId, needle, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.ExternalReference, needle, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.IdempotencyKey, needle, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<TransferRetryAttempt> GetRetryHistory(string idOrReference)
    {
        var transfer = FindTransfer(idOrReference);
        if (transfer is null)
        {
            return [];
        }

        return _retryHistory.TryGetValue(transfer.TransferId, out var history)
            ? history
            : [];
    }

    public ChannelHealthSnapshot? GetChannelHealth(string channel)
    {
        if (string.IsNullOrWhiteSpace(channel))
        {
            return null;
        }

        var normalized = NormalizeChannelKey(channel);
        return _channels.TryGetValue(normalized, out var snapshot) ? snapshot : null;
    }

    private static string NormalizeChannelKey(string channel)
    {
        var compact = channel.Trim().ToLowerInvariant()
            .Replace("-api", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        return compact switch
        {
            "nipoutward" => "NIP-Outward",
            "mobilebanking" => "MobileBanking",
            "posacquiring" => "POS-Acquiring",
            _ => channel.Trim()
        };
    }
}
