using System.Text.RegularExpressions;
using Dapper;
using LedgerDiagnostics.McpServer.Configuration;
using LedgerDiagnostics.McpServer.Domain;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LedgerDiagnostics.McpServer.Data;

public sealed partial class PostgresLedgerRepository : ILedgerDiagnosticsRepository
{
    private readonly LedgerDiagnosticsOptions _options;
    private readonly string _schema;

    public PostgresLedgerRepository(IOptions<LedgerDiagnosticsOptions> options)
    {
        _options = options.Value;
        if (!SchemaNameRegex().IsMatch(_options.SchemaName))
        {
            throw new InvalidOperationException(
                $"Invalid PostgreSQL schema name '{_options.SchemaName}'. Use letters, digits, and underscores only.");
        }

        _schema = _options.SchemaName;
    }

    public string BackendName => "Postgres";

    public async Task EnsureInitializedAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.AutoMigrateAndSeed)
        {
            return;
        }

        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);
        await conn.OpenAsync(cancellationToken);

        var ddl = $"""
            CREATE SCHEMA IF NOT EXISTS "{_schema}";

            CREATE TABLE IF NOT EXISTS "{_schema}".transfers (
                transfer_id TEXT PRIMARY KEY,
                idempotency_key TEXT NOT NULL UNIQUE,
                channel TEXT NOT NULL,
                institution_type TEXT NOT NULL,
                amount NUMERIC(18, 2) NOT NULL,
                currency TEXT NOT NULL,
                source_account_masked TEXT NOT NULL,
                beneficiary_account_masked TEXT NOT NULL,
                ledger_status TEXT NOT NULL,
                settlement_status TEXT NOT NULL,
                failure_code TEXT NULL,
                failure_reason TEXT NULL,
                payload_hash TEXT NOT NULL,
                created_at_utc TIMESTAMPTZ NOT NULL,
                last_updated_at_utc TIMESTAMPTZ NOT NULL,
                retry_flagged BOOLEAN NOT NULL DEFAULT FALSE,
                retry_ticket_id TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS "{_schema}".transfer_retry_attempts (
                attempt_id TEXT PRIMARY KEY,
                transfer_id TEXT NOT NULL REFERENCES "{_schema}".transfers(transfer_id),
                attempt_number INT NOT NULL,
                idempotency_key TEXT NOT NULL,
                payload_hash TEXT NOT NULL,
                payload_hash_matched BOOLEAN NOT NULL,
                response_code TEXT NOT NULL,
                outcome TEXT NOT NULL,
                latency_ms INT NOT NULL,
                attempted_at_utc TIMESTAMPTZ NOT NULL,
                notes TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "{_schema}".channel_health (
                channel TEXT PRIMARY KEY,
                status TEXT NOT NULL,
                success_rate_percent DOUBLE PRECISION NOT NULL,
                error_rate_percent DOUBLE PRECISION NOT NULL,
                p95_latency_ms INT NOT NULL,
                open_timeout_count INT NOT NULL,
                last_incident_code TEXT NULL,
                summary TEXT NOT NULL,
                window_minutes INT NOT NULL,
                observed_at_utc TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS "{_schema}".retry_flags (
                ticket_id TEXT PRIMARY KEY,
                transfer_id TEXT NOT NULL REFERENCES "{_schema}".transfers(transfer_id),
                idempotency_key TEXT NOT NULL UNIQUE,
                request_fingerprint TEXT NOT NULL,
                reason TEXT NOT NULL,
                requested_by TEXT NOT NULL,
                confirmation_method TEXT NOT NULL DEFAULT 'Unknown',
                approver_note TEXT NULL,
                created_at_utc TIMESTAMPTZ NOT NULL
            );

            ALTER TABLE "{_schema}".retry_flags
                ADD COLUMN IF NOT EXISTS confirmation_method TEXT NOT NULL DEFAULT 'Unknown';

            ALTER TABLE "{_schema}".retry_flags
                ADD COLUMN IF NOT EXISTS approver_note TEXT NULL;
            """;

        await conn.ExecuteAsync(new CommandDefinition(ddl, cancellationToken: cancellationToken));

        var seed = SeedLedgerData.CreateDefault(DateTimeOffset.UtcNow);

        var insertTransferSql = $"""
            INSERT INTO "{_schema}".transfers (
                transfer_id, idempotency_key, channel, institution_type, amount, currency,
                source_account_masked, beneficiary_account_masked, ledger_status, settlement_status,
                failure_code, failure_reason, payload_hash, created_at_utc, last_updated_at_utc,
                retry_flagged, retry_ticket_id
            )
            VALUES (
                @TransferId, @IdempotencyKey, @Channel, @InstitutionType, @Amount, @Currency,
                @SourceAccountMasked, @BeneficiaryAccountMasked, @LedgerStatus, @SettlementStatus,
                @FailureCode, @FailureReason, @PayloadHash, @CreatedAtUtc, @LastUpdatedAtUtc,
                @RetryFlagged, @RetryTicketId
            )
            ON CONFLICT (transfer_id) DO NOTHING;
            """;

        foreach (var t in seed.Transfers)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                insertTransferSql,
                new
                {
                    t.TransferId,
                    t.IdempotencyKey,
                    t.Channel,
                    t.InstitutionType,
                    t.Amount,
                    t.Currency,
                    t.SourceAccountMasked,
                    t.BeneficiaryAccountMasked,
                    t.LedgerStatus,
                    t.SettlementStatus,
                    t.FailureCode,
                    t.FailureReason,
                    t.PayloadHash,
                    CreatedAtUtc = t.CreatedAtUtc.UtcDateTime,
                    LastUpdatedAtUtc = t.LastUpdatedAtUtc.UtcDateTime,
                    t.RetryFlagged,
                    t.RetryTicketId
                },
                cancellationToken: cancellationToken));
        }

        var insertAttemptSql = $"""
            INSERT INTO "{_schema}".transfer_retry_attempts (
                attempt_id, transfer_id, attempt_number, idempotency_key, payload_hash,
                payload_hash_matched, response_code, outcome, latency_ms, attempted_at_utc, notes
            )
            VALUES (
                @AttemptId, @TransferId, @AttemptNumber, @IdempotencyKey, @PayloadHash,
                @PayloadHashMatched, @ResponseCode, @Outcome, @LatencyMs, @AttemptedAtUtc, @Notes
            )
            ON CONFLICT (attempt_id) DO NOTHING;
            """;

        foreach (var a in seed.RetryAttempts)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                insertAttemptSql,
                new
                {
                    a.AttemptId,
                    a.TransferId,
                    a.AttemptNumber,
                    a.IdempotencyKey,
                    a.PayloadHash,
                    a.PayloadHashMatched,
                    a.ResponseCode,
                    a.Outcome,
                    a.LatencyMs,
                    AttemptedAtUtc = a.AttemptedAtUtc.UtcDateTime,
                    a.Notes
                },
                cancellationToken: cancellationToken));
        }

        var insertChannelSql = $"""
            INSERT INTO "{_schema}".channel_health (
                channel, status, success_rate_percent, error_rate_percent, p95_latency_ms,
                open_timeout_count, last_incident_code, summary, window_minutes, observed_at_utc
            )
            VALUES (
                @Channel, @Status, @SuccessRatePercent, @ErrorRatePercent, @P95LatencyMs,
                @OpenTimeoutCount, @LastIncidentCode, @Summary, @WindowMinutes, @ObservedAtUtc
            )
            ON CONFLICT (channel) DO NOTHING;
            """;

        foreach (var c in seed.ChannelHealth)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                insertChannelSql,
                new
                {
                    c.Channel,
                    c.Status,
                    c.SuccessRatePercent,
                    c.ErrorRatePercent,
                    c.P95LatencyMs,
                    c.OpenTimeoutCount,
                    c.LastIncidentCode,
                    c.Summary,
                    c.WindowMinutes,
                    ObservedAtUtc = c.ObservedAtUtc.UtcDateTime
                },
                cancellationToken: cancellationToken));
        }
    }

    public async Task<TransferStatusRecord?> LookupTransferAsync(
        string transferIdOrIdempotencyKey,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                transfer_id AS TransferId,
                idempotency_key AS IdempotencyKey,
                channel AS Channel,
                institution_type AS InstitutionType,
                amount AS Amount,
                currency AS Currency,
                source_account_masked AS SourceAccountMasked,
                beneficiary_account_masked AS BeneficiaryAccountMasked,
                ledger_status AS LedgerStatus,
                settlement_status AS SettlementStatus,
                failure_code AS FailureCode,
                failure_reason AS FailureReason,
                payload_hash AS PayloadHash,
                created_at_utc AS CreatedAtUtc,
                last_updated_at_utc AS LastUpdatedAtUtc,
                retry_flagged AS RetryFlagged,
                retry_ticket_id AS RetryTicketId
            FROM "{_schema}".transfers
            WHERE LOWER(transfer_id) = LOWER(@Key)
               OR LOWER(idempotency_key) = LOWER(@Key)
            LIMIT 1;
            """;

        var row = await conn.QueryFirstOrDefaultAsync<TransferRow>(new CommandDefinition(
            sql,
            new { Key = transferIdOrIdempotencyKey.Trim() },
            cancellationToken: cancellationToken));

        return row?.ToRecord();
    }

    public async Task<IReadOnlyList<TransferRetryAttemptRecord>> GetRetryHistoryAsync(
        string transferId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                a.attempt_id AS AttemptId,
                a.transfer_id AS TransferId,
                a.attempt_number AS AttemptNumber,
                a.idempotency_key AS IdempotencyKey,
                a.payload_hash AS PayloadHash,
                a.payload_hash_matched AS PayloadHashMatched,
                a.response_code AS ResponseCode,
                a.outcome AS Outcome,
                a.latency_ms AS LatencyMs,
                a.attempted_at_utc AS AttemptedAtUtc,
                a.notes AS Notes
            FROM "{_schema}".transfer_retry_attempts a
            LEFT JOIN "{_schema}".transfers t ON t.transfer_id = a.transfer_id
            WHERE LOWER(a.transfer_id) = LOWER(@Key)
               OR LOWER(t.idempotency_key) = LOWER(@Key)
            ORDER BY a.attempt_number ASC;
            """;

        var rows = await conn.QueryAsync<RetryAttemptRow>(new CommandDefinition(
            sql,
            new { Key = transferId.Trim() },
            cancellationToken: cancellationToken));

        return rows.Select(r => r.ToRecord()).ToArray();
    }

    public async Task<IReadOnlyList<ChannelHealthRecord>> GetChannelHealthAsync(
        string? channel,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                channel AS Channel,
                status AS Status,
                success_rate_percent AS SuccessRatePercent,
                error_rate_percent AS ErrorRatePercent,
                p95_latency_ms AS P95LatencyMs,
                open_timeout_count AS OpenTimeoutCount,
                last_incident_code AS LastIncidentCode,
                summary AS Summary,
                window_minutes AS WindowMinutes,
                observed_at_utc AS ObservedAtUtc
            FROM "{_schema}".channel_health
            WHERE (@Channel IS NULL OR LOWER(channel) = LOWER(@Channel))
            ORDER BY channel ASC;
            """;

        var filter = string.IsNullOrWhiteSpace(channel) ? null : channel.Trim();
        var rows = await conn.QueryAsync<ChannelHealthRow>(new CommandDefinition(
            sql,
            new { Channel = filter },
            cancellationToken: cancellationToken));

        return rows.Select(r => r.ToRecord()).ToArray();
    }

    public async Task<IReadOnlyList<PendingSuspenseTransferRecord>> ListPendingSuspenseTransfersAsync(
        int minAgeMinutes,
        string? channel,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                transfer_id AS TransferId,
                idempotency_key AS IdempotencyKey,
                channel AS Channel,
                institution_type AS InstitutionType,
                amount AS Amount,
                currency AS Currency,
                source_account_masked AS SourceAccountMasked,
                beneficiary_account_masked AS BeneficiaryAccountMasked,
                ledger_status AS LedgerStatus,
                settlement_status AS SettlementStatus,
                failure_code AS FailureCode,
                failure_reason AS FailureReason,
                payload_hash AS PayloadHash,
                created_at_utc AS CreatedAtUtc,
                last_updated_at_utc AS LastUpdatedAtUtc,
                retry_flagged AS RetryFlagged,
                retry_ticket_id AS RetryTicketId
            FROM "{_schema}".transfers
            WHERE (
                    LOWER(settlement_status) IN ('unknown', 'delayed')
                 OR LOWER(ledger_status) IN ('suspensepending', 'memohold')
                  )
              AND (@Channel IS NULL OR LOWER(channel) = LOWER(@Channel))
              AND EXTRACT(EPOCH FROM (NOW() - created_at_utc)) / 60.0 >= @MinAgeMinutes
            ORDER BY created_at_utc ASC
            LIMIT @Limit;
            """;

        var filter = string.IsNullOrWhiteSpace(channel) ? null : channel.Trim();
        var now = DateTimeOffset.UtcNow;

        var rows = await conn.QueryAsync<TransferRow>(new CommandDefinition(
            sql,
            new { Channel = filter, MinAgeMinutes = minAgeMinutes, Limit = limit },
            cancellationToken: cancellationToken));

        return rows
            .Select(r => r.ToRecord())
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
            .ToArray();
    }

    public async Task<LedgerStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                (SELECT COUNT(*)::int FROM "{_schema}".transfers) AS TransferCount,
                (SELECT COUNT(*)::int FROM "{_schema}".transfer_retry_attempts) AS RetryAttemptCount,
                (SELECT COUNT(*)::int FROM "{_schema}".channel_health) AS ChannelCount,
                (SELECT COUNT(*)::int FROM "{_schema}".transfers
                 WHERE LOWER(settlement_status) IN ('unknown', 'delayed')
                    OR LOWER(ledger_status) IN ('suspensepending', 'memohold')) AS PendingSuspenseCount,
                (SELECT COUNT(*)::int FROM "{_schema}".transfers
                 WHERE retry_flagged = TRUE) AS RetryFlagCount;
            """;

        return await conn.QuerySingleAsync<LedgerStats>(new CommandDefinition(sql, cancellationToken: cancellationToken));
    }

    public async Task<RetryFlagRecord?> GetRetryFlagByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                ticket_id AS TicketId,
                transfer_id AS TransferId,
                idempotency_key AS IdempotencyKey,
                request_fingerprint AS RequestFingerprint,
                reason AS Reason,
                requested_by AS RequestedBy,
                confirmation_method AS ConfirmationMethod,
                approver_note AS ApproverNote,
                created_at_utc AS CreatedAtUtc
            FROM "{_schema}".retry_flags
            WHERE LOWER(idempotency_key) = LOWER(@Key)
            LIMIT 1;
            """;

        var row = await conn.QueryFirstOrDefaultAsync<RetryFlagRow>(new CommandDefinition(
            sql,
            new { Key = idempotencyKey.Trim() },
            cancellationToken: cancellationToken));

        return row?.ToRecord();
    }

    public async Task<CreateRetryFlagResult> FlagTransferForRetryAsync(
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

        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);
        await conn.OpenAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        var existingSql = $"""
            SELECT
                ticket_id AS TicketId,
                transfer_id AS TransferId,
                idempotency_key AS IdempotencyKey,
                request_fingerprint AS RequestFingerprint,
                reason AS Reason,
                requested_by AS RequestedBy,
                confirmation_method AS ConfirmationMethod,
                approver_note AS ApproverNote,
                created_at_utc AS CreatedAtUtc
            FROM "{_schema}".retry_flags
            WHERE LOWER(idempotency_key) = LOWER(@Key)
            LIMIT 1;
            """;

        var existingRow = await conn.QueryFirstOrDefaultAsync<RetryFlagRow>(new CommandDefinition(
            existingSql,
            new { Key = normalizedKey },
            transaction: tx,
            cancellationToken: cancellationToken));

        if (existingRow is not null)
        {
            await tx.RollbackAsync(cancellationToken);
            var existing = existingRow.ToRecord();
            if (string.Equals(existing.RequestFingerprint, requestFingerprint, StringComparison.Ordinal))
            {
                return new CreateRetryFlagResult(
                    RetryFlagStoreOutcome.IdempotentReplay,
                    existing,
                    existing.TicketId,
                    $"Idempotent replay: returning existing retry ticket '{existing.TicketId}'.");
            }

            return new CreateRetryFlagResult(
                RetryFlagStoreOutcome.IdempotencyConflict,
                null,
                existing.TicketId,
                $"Idempotency key '{normalizedKey}' was already used with different parameters (ticket '{existing.TicketId}').");
        }

        var lockTransferSql = $"""
            SELECT
                transfer_id AS TransferId,
                retry_flagged AS RetryFlagged,
                retry_ticket_id AS RetryTicketId
            FROM "{_schema}".transfers
            WHERE LOWER(transfer_id) = LOWER(@TransferId)
            FOR UPDATE;
            """;

        var lockedTransfer = await conn.QueryFirstOrDefaultAsync<TransferLockRow>(new CommandDefinition(
            lockTransferSql,
            new { TransferId = normalizedTransferId },
            transaction: tx,
            cancellationToken: cancellationToken));

        if (lockedTransfer is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return new CreateRetryFlagResult(
                RetryFlagStoreOutcome.NotFound,
                null,
                null,
                $"Transfer '{normalizedTransferId}' was not found.");
        }

        if (lockedTransfer.RetryFlagged)
        {
            await tx.RollbackAsync(cancellationToken);
            return new CreateRetryFlagResult(
                RetryFlagStoreOutcome.AlreadyFlagged,
                null,
                lockedTransfer.RetryTicketId,
                $"Transfer '{lockedTransfer.TransferId}' is already flagged under ticket '{lockedTransfer.RetryTicketId ?? "unknown"}'.");
        }

        var now = DateTimeOffset.UtcNow;
        var ticketId = $"RTY-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        var cleanedNote = string.IsNullOrWhiteSpace(approverNote) ? null : approverNote.Trim();

        var insertSql = $"""
            INSERT INTO "{_schema}".retry_flags (
                ticket_id, transfer_id, idempotency_key, request_fingerprint,
                reason, requested_by, confirmation_method, approver_note, created_at_utc
            )
            VALUES (
                @TicketId, @TransferId, @IdempotencyKey, @RequestFingerprint,
                @Reason, @RequestedBy, @ConfirmationMethod, @ApproverNote, @CreatedAtUtc
            );
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            insertSql,
            new
            {
                TicketId = ticketId,
                TransferId = lockedTransfer.TransferId,
                IdempotencyKey = normalizedKey,
                RequestFingerprint = requestFingerprint,
                Reason = reason.Trim(),
                RequestedBy = requestedBy.Trim(),
                ConfirmationMethod = confirmationMethod,
                ApproverNote = cleanedNote,
                CreatedAtUtc = now.UtcDateTime
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        var updateTransferSql = $"""
            UPDATE "{_schema}".transfers
            SET retry_flagged = TRUE,
                retry_ticket_id = @TicketId,
                last_updated_at_utc = @UpdatedAtUtc
            WHERE transfer_id = @TransferId;
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            updateTransferSql,
            new
            {
                TicketId = ticketId,
                UpdatedAtUtc = now.UtcDateTime,
                TransferId = lockedTransfer.TransferId
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        var flag = new RetryFlagRecord(
            TicketId: ticketId,
            TransferId: lockedTransfer.TransferId,
            IdempotencyKey: normalizedKey,
            RequestFingerprint: requestFingerprint,
            Reason: reason.Trim(),
            RequestedBy: requestedBy.Trim(),
            ConfirmationMethod: confirmationMethod,
            ApproverNote: cleanedNote,
            CreatedAtUtc: now);

        return new CreateRetryFlagResult(
            RetryFlagStoreOutcome.Created,
            flag,
            ticketId,
            $"Transfer '{lockedTransfer.TransferId}' flagged for idempotent retry under ticket '{ticketId}'.");
    }

    public async Task<IReadOnlyList<RetryFlagRecord>> ListRetryFlagsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = new NpgsqlConnection(_options.PostgresConnectionString);

        var sql = $"""
            SELECT
                ticket_id AS TicketId,
                transfer_id AS TransferId,
                idempotency_key AS IdempotencyKey,
                request_fingerprint AS RequestFingerprint,
                reason AS Reason,
                requested_by AS RequestedBy,
                confirmation_method AS ConfirmationMethod,
                approver_note AS ApproverNote,
                created_at_utc AS CreatedAtUtc
            FROM "{_schema}".retry_flags
            ORDER BY created_at_utc DESC;
            """;

        var rows = await conn.QueryAsync<RetryFlagRow>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        return rows.Select(r => r.ToRecord()).ToArray();
    }

    private sealed class TransferLockRow
    {
        public string TransferId { get; set; } = string.Empty;
        public bool RetryFlagged { get; set; }
        public string? RetryTicketId { get; set; }
    }

    private sealed class RetryFlagRow
    {
        public string TicketId { get; set; } = string.Empty;
        public string TransferId { get; set; } = string.Empty;
        public string IdempotencyKey { get; set; } = string.Empty;
        public string RequestFingerprint { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public string RequestedBy { get; set; } = string.Empty;
        public string ConfirmationMethod { get; set; } = string.Empty;
        public string? ApproverNote { get; set; }
        public DateTime CreatedAtUtc { get; set; }

        public RetryFlagRecord ToRecord() => new(
            TicketId, TransferId, IdempotencyKey, RequestFingerprint, Reason,
            RequestedBy, ConfirmationMethod, ApproverNote, AsUtc(CreatedAtUtc));
    }

    private static DateTimeOffset AsUtc(DateTime dt) =>
        new(DateTime.SpecifyKind(dt, DateTimeKind.Utc));

    private sealed class TransferRow
    {
        public string TransferId { get; set; } = string.Empty;
        public string IdempotencyKey { get; set; } = string.Empty;
        public string Channel { get; set; } = string.Empty;
        public string InstitutionType { get; set; } = string.Empty;
        public decimal Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public string SourceAccountMasked { get; set; } = string.Empty;
        public string BeneficiaryAccountMasked { get; set; } = string.Empty;
        public string LedgerStatus { get; set; } = string.Empty;
        public string SettlementStatus { get; set; } = string.Empty;
        public string? FailureCode { get; set; }
        public string? FailureReason { get; set; }
        public string PayloadHash { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; }
        public DateTime LastUpdatedAtUtc { get; set; }
        public bool RetryFlagged { get; set; }
        public string? RetryTicketId { get; set; }

        public TransferStatusRecord ToRecord() => new(
            TransferId, IdempotencyKey, Channel, InstitutionType, Amount, Currency,
            SourceAccountMasked, BeneficiaryAccountMasked, LedgerStatus, SettlementStatus,
            FailureCode, FailureReason, PayloadHash, AsUtc(CreatedAtUtc), AsUtc(LastUpdatedAtUtc),
            RetryFlagged, RetryTicketId);
    }

    private sealed class RetryAttemptRow
    {
        public string AttemptId { get; set; } = string.Empty;
        public string TransferId { get; set; } = string.Empty;
        public int AttemptNumber { get; set; }
        public string IdempotencyKey { get; set; } = string.Empty;
        public string PayloadHash { get; set; } = string.Empty;
        public bool PayloadHashMatched { get; set; }
        public string ResponseCode { get; set; } = string.Empty;
        public string Outcome { get; set; } = string.Empty;
        public int LatencyMs { get; set; }
        public DateTime AttemptedAtUtc { get; set; }
        public string Notes { get; set; } = string.Empty;

        public TransferRetryAttemptRecord ToRecord() => new(
            AttemptId, TransferId, AttemptNumber, IdempotencyKey, PayloadHash,
            PayloadHashMatched, ResponseCode, Outcome, LatencyMs, AsUtc(AttemptedAtUtc), Notes);
    }

    private sealed class ChannelHealthRow
    {
        public string Channel { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public double SuccessRatePercent { get; set; }
        public double ErrorRatePercent { get; set; }
        public int P95LatencyMs { get; set; }
        public int OpenTimeoutCount { get; set; }
        public string? LastIncidentCode { get; set; }
        public string Summary { get; set; } = string.Empty;
        public int WindowMinutes { get; set; }
        public DateTime ObservedAtUtc { get; set; }

        public ChannelHealthRecord ToRecord() => new(
            Channel, Status, SuccessRatePercent, ErrorRatePercent, P95LatencyMs,
            OpenTimeoutCount, LastIncidentCode, Summary, WindowMinutes, AsUtc(ObservedAtUtc));
    }

    [GeneratedRegex(@"^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex SchemaNameRegex();
}
