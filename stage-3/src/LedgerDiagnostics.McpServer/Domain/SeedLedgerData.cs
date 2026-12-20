namespace LedgerDiagnostics.McpServer.Domain;

public sealed record SeedDataset(
    IReadOnlyList<TransferStatusRecord> Transfers,
    IReadOnlyList<TransferRetryAttemptRecord> RetryAttempts,
    IReadOnlyList<ChannelHealthRecord> ChannelHealth);

public static class SeedLedgerData
{
    public static SeedDataset CreateDefault(DateTimeOffset nowUtc)
    {
        var transfers = new List<TransferStatusRecord>
        {
            new(
                TransferId: "NIP-20261208-88412",
                IdempotencyKey: "idem-nip-88412",
                Channel: "NIP-Outward",
                InstitutionType: "CommercialBank",
                Amount: 245_000.00m,
                Currency: "NGN",
                SourceAccountMasked: "****4821",
                BeneficiaryAccountMasked: "****9013",
                LedgerStatus: "Debited",
                SettlementStatus: "Unknown",
                FailureCode: "HTTP-504",
                FailureReason: "NIBSS gateway timeout after 30012ms following local ledger debit.",
                PayloadHash: "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                CreatedAtUtc: nowUtc.AddMinutes(-52),
                LastUpdatedAtUtc: nowUtc.AddMinutes(-49),
                RetryFlagged: false,
                RetryTicketId: null),

            new(
                TransferId: "TXN-90127",
                IdempotencyKey: "idem-77a9c1",
                Channel: "MobileBanking",
                InstitutionType: "CommercialBank",
                Amount: 85_000.00m,
                Currency: "NGN",
                SourceAccountMasked: "****1142",
                BeneficiaryAccountMasked: "****6678",
                LedgerStatus: "Posted",
                SettlementStatus: "Settled",
                FailureCode: null,
                FailureReason: null,
                PayloadHash: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                CreatedAtUtc: nowUtc.AddMinutes(-38),
                LastUpdatedAtUtc: nowUtc.AddMinutes(-37),
                RetryFlagged: false,
                RetryTicketId: null),

            new(
                TransferId: "TXN-77204",
                IdempotencyKey: "idem-pos-77204",
                Channel: "POS-Acquiring",
                InstitutionType: "MicrofinanceBank",
                Amount: 42_500.00m,
                Currency: "NGN",
                SourceAccountMasked: "****5530",
                BeneficiaryAccountMasked: "****2084",
                LedgerStatus: "MemoHold",
                SettlementStatus: "Failed",
                FailureCode: "DE39=91",
                FailureReason: "ISO-8583 0210 response DE39=91 (Issuer or switch inoperative) from Switch-B.",
                PayloadHash: "c4ca4238a0b923820dcc509a6f75849b2c4e6f8a0b1d3e5f7a9b1c3d5e7f9a1b",
                CreatedAtUtc: nowUtc.AddMinutes(-28),
                LastUpdatedAtUtc: nowUtc.AddMinutes(-26),
                RetryFlagged: false,
                RetryTicketId: null),

            new(
                TransferId: "NIP-20261208-91005",
                IdempotencyKey: "idem-nip-91005",
                Channel: "NIP-Outward",
                InstitutionType: "PaymentServiceBank",
                Amount: 1_250_000.00m,
                Currency: "NGN",
                SourceAccountMasked: "****7709",
                BeneficiaryAccountMasked: "****3315",
                LedgerStatus: "SuspensePending",
                SettlementStatus: "Delayed",
                FailureCode: "NIBSS-99",
                FailureReason: "Beneficiary bank queued settlement acknowledgement; response code 99 (pending).",
                PayloadHash: "7f83b1657ff1fc53b92dc18148a1d65dfc2d4b1fa3d677284addd200126d9069",
                CreatedAtUtc: nowUtc.AddMinutes(-95),
                LastUpdatedAtUtc: nowUtc.AddMinutes(-60),
                RetryFlagged: false,
                RetryTicketId: null),

            new(
                TransferId: "TXN-99410",
                IdempotencyKey: "idem-core-99410",
                Channel: "CoreLedger",
                InstitutionType: "CommercialBank",
                Amount: 510_000.00m,
                Currency: "NGN",
                SourceAccountMasked: "****8812",
                BeneficiaryAccountMasked: "****4401",
                LedgerStatus: "Failed",
                SettlementStatus: "NotDispatched",
                FailureCode: "DEADLOCK-40P01",
                FailureReason: "PostgreSQL serialization/deadlock failure during batch GL posting; no debit posted.",
                PayloadHash: "4b227777d4dd1fc61c6f884f48641d02b4d121d3fd328cb08b5531fcacdabf8a",
                CreatedAtUtc: nowUtc.AddMinutes(-12),
                LastUpdatedAtUtc: nowUtc.AddMinutes(-11),
                RetryFlagged: false,
                RetryTicketId: null)
        };

        var retryAttempts = new List<TransferRetryAttemptRecord>
        {
            new(
                AttemptId: "RET-88412-1",
                TransferId: "NIP-20261208-88412",
                AttemptNumber: 1,
                IdempotencyKey: "idem-nip-88412",
                PayloadHash: "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                PayloadHashMatched: true,
                ResponseCode: "HTTP-504",
                Outcome: "GatewayTimeout",
                LatencyMs: 30_012,
                AttemptedAtUtc: nowUtc.AddMinutes(-52),
                Notes: "Initial FundTransferSingleCredit dispatch timed out after local debit."),
            new(
                AttemptId: "RET-88412-2",
                TransferId: "NIP-20261208-88412",
                AttemptNumber: 2,
                IdempotencyKey: "idem-nip-88412",
                PayloadHash: "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                PayloadHashMatched: true,
                ResponseCode: "TSQ-PENDING",
                Outcome: "Unconfirmed",
                LatencyMs: 4_850,
                AttemptedAtUtc: nowUtc.AddMinutes(-49),
                Notes: "Automated TSQ returned no final settlement state; requires follow-up TSQ."),

            new(
                AttemptId: "RET-90127-1",
                TransferId: "TXN-90127",
                AttemptNumber: 1,
                IdempotencyKey: "idem-77a9c1",
                PayloadHash: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                PayloadHashMatched: true,
                ResponseCode: "HTTP-200",
                Outcome: "Settled",
                LatencyMs: 284,
                AttemptedAtUtc: nowUtc.AddMinutes(-38),
                Notes: "Original mobile transfer debited and settled."),
            new(
                AttemptId: "RET-90127-2",
                TransferId: "TXN-90127",
                AttemptNumber: 2,
                IdempotencyKey: "idem-77a9c1",
                PayloadHash: "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
                PayloadHashMatched: false,
                ResponseCode: "HTTP-409",
                Outcome: "PayloadMismatchRejected",
                LatencyMs: 18,
                AttemptedAtUtc: nowUtc.AddMinutes(-37).AddSeconds(10),
                Notes: "ERR_IDEMPOTENCY_PAYLOAD_MISMATCH: client reused key with altered payload."),
            new(
                AttemptId: "RET-90127-3",
                TransferId: "TXN-90127",
                AttemptNumber: 3,
                IdempotencyKey: "idem-77a9c1",
                PayloadHash: "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
                PayloadHashMatched: false,
                ResponseCode: "HTTP-409",
                Outcome: "PayloadMismatchRejected",
                LatencyMs: 16,
                AttemptedAtUtc: nowUtc.AddMinutes(-37).AddSeconds(22),
                Notes: "Duplicate retry rejected; no double-debit."),
            new(
                AttemptId: "RET-90127-4",
                TransferId: "TXN-90127",
                AttemptNumber: 4,
                IdempotencyKey: "idem-77a9c1",
                PayloadHash: "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
                PayloadHashMatched: false,
                ResponseCode: "HTTP-409",
                Outcome: "PayloadMismatchRejected",
                LatencyMs: 15,
                AttemptedAtUtc: nowUtc.AddMinutes(-37).AddSeconds(35),
                Notes: "Client backoff halted after fourth 409 conflict."),

            new(
                AttemptId: "RET-77204-1",
                TransferId: "TXN-77204",
                AttemptNumber: 1,
                IdempotencyKey: "idem-pos-77204",
                PayloadHash: "c4ca4238a0b923820dcc509a6f75849b2c4e6f8a0b1d3e5f7a9b1c3d5e7f9a1b",
                PayloadHashMatched: true,
                ResponseCode: "DE39=91",
                Outcome: "SwitchInoperative",
                LatencyMs: 4_210,
                AttemptedAtUtc: nowUtc.AddMinutes(-28),
                Notes: "Switch-B returned 0210 DE39=91; memo-hold retained pending SAF check."),
            new(
                AttemptId: "RET-77204-2",
                TransferId: "TXN-77204",
                AttemptNumber: 2,
                IdempotencyKey: "idem-pos-77204",
                PayloadHash: "c4ca4238a0b923820dcc509a6f75849b2c4e6f8a0b1d3e5f7a9b1c3d5e7f9a1b",
                PayloadHashMatched: true,
                ResponseCode: "DE39=91",
                Outcome: "SwitchInoperative",
                LatencyMs: 4_015,
                AttemptedAtUtc: nowUtc.AddMinutes(-26),
                Notes: "Second attempt failed identically; route candidate to Switch-A or manual release."),

            new(
                AttemptId: "RET-91005-1",
                TransferId: "NIP-20261208-91005",
                AttemptNumber: 1,
                IdempotencyKey: "idem-nip-91005",
                PayloadHash: "7f83b1657ff1fc53b92dc18148a1d65dfc2d4b1fa3d677284addd200126d9069",
                PayloadHashMatched: true,
                ResponseCode: "NIBSS-99",
                Outcome: "DelayedSettlement",
                LatencyMs: 8_940,
                AttemptedAtUtc: nowUtc.AddMinutes(-95),
                Notes: "Queued for delayed settlement reconciliation."),

            new(
                AttemptId: "RET-99410-1",
                TransferId: "TXN-99410",
                AttemptNumber: 1,
                IdempotencyKey: "idem-core-99410",
                PayloadHash: "4b227777d4dd1fc61c6f884f48641d02b4d121d3fd328cb08b5531fcacdabf8a",
                PayloadHashMatched: true,
                ResponseCode: "PG-40P01",
                Outcome: "DeadlockRolledBack",
                LatencyMs: 1_240,
                AttemptedAtUtc: nowUtc.AddMinutes(-12),
                Notes: "Transaction cleanly rolled back before debit; safe for idempotent retry.")
        };

        var channels = new List<ChannelHealthRecord>
        {
            new(
                Channel: "NIP-Outward",
                Status: "Degraded",
                SuccessRatePercent: 93.4,
                ErrorRatePercent: 6.6,
                P95LatencyMs: 14_820,
                OpenTimeoutCount: 19,
                LastIncidentCode: "HTTP-504",
                Summary: "Elevated NIBSS gateway timeouts and delayed settlement acks; enforce TSQ before any reversal.",
                WindowMinutes: 60,
                ObservedAtUtc: nowUtc),

            new(
                Channel: "POS-Acquiring",
                Status: "Degraded",
                SuccessRatePercent: 95.8,
                ErrorRatePercent: 4.2,
                P95LatencyMs: 3_950,
                OpenTimeoutCount: 7,
                LastIncidentCode: "DE39=91",
                Summary: "Intermittent DE39=91 responses from Switch-B; memo-hold queue elevated.",
                WindowMinutes: 60,
                ObservedAtUtc: nowUtc),

            new(
                Channel: "MobileBanking",
                Status: "Healthy",
                SuccessRatePercent: 99.6,
                ErrorRatePercent: 0.4,
                P95LatencyMs: 310,
                OpenTimeoutCount: 0,
                LastIncidentCode: "HTTP-409",
                Summary: "Operating normally. Occasional client-side 409 idempotency key reuse conflicts.",
                WindowMinutes: 60,
                ObservedAtUtc: nowUtc),

            new(
                Channel: "CoreLedger",
                Status: "Healthy",
                SuccessRatePercent: 99.8,
                ErrorRatePercent: 0.2,
                P95LatencyMs: 145,
                OpenTimeoutCount: 0,
                LastIncidentCode: "DEADLOCK-40P01",
                Summary: "GL posting throughput nominal; isolated deadlock during EOD batch contention.",
                WindowMinutes: 60,
                ObservedAtUtc: nowUtc)
        };

        return new SeedDataset(transfers, retryAttempts, channels);
    }

    public static bool IsPendingSuspense(TransferStatusRecord transfer) =>
        transfer.SettlementStatus.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
        transfer.SettlementStatus.Equals("Delayed", StringComparison.OrdinalIgnoreCase) ||
        transfer.LedgerStatus.Equals("SuspensePending", StringComparison.OrdinalIgnoreCase) ||
        transfer.LedgerStatus.Equals("MemoHold", StringComparison.OrdinalIgnoreCase);

    public static string GetRecommendedCheck(TransferStatusRecord transfer) =>
        transfer.FailureCode switch
        {
            "HTTP-504" => "Run idempotent Transaction Status Query (TSQ) against NIBSS before any reversal.",
            "NIBSS-99" => "Check NIBSS delayed settlement batch report and confirm beneficiary credit state.",
            "DE39=91" => "Confirm Switch-B SAF queue and release memo-hold only if no clearing advice arrived.",
            _ => "Inspect ledger journal and upstream settlement confirmation before taking action."
        };
}
