using System.Text.Json;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using McpProtocolServer = ModelContextProtocol.Server.McpServer;

namespace LedgerDiagnostics.Tests;

public sealed class LedgerRemediationToolsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private sealed class StubConfirmationGate(RetryConfirmationOutcome outcome) : IRetryConfirmationGate
    {
        public int CallCount { get; private set; }

        public Task<RetryConfirmationOutcome> ConfirmAsync(
            McpProtocolServer? server,
            RetryConfirmationRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(outcome);
        }
    }

    private static (InMemoryLedgerRepository Repo, LedgerRemediationTools Tools) CreateWithRealGate()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var tools = new LedgerRemediationTools(
            repo,
            new McpRetryConfirmationGate(),
            NullLogger<LedgerRemediationTools>.Instance);
        return (repo, tools);
    }

    [Theory]
    [InlineData("", "idem-1", "Valid reason for retrying transfer", "uzoma.sre")]
    [InlineData("TXN-99410", "bad key!", "Valid reason for retrying transfer", "uzoma.sre")]
    [InlineData("TXN-99410", "idem-1", "short", "uzoma.sre")]
    [InlineData("TXN-99410", "idem-1", "Valid reason for retrying transfer", "x")]
    public async Task FlagTransferForRetryAsync_RejectsInvalidInputs(
        string transferId,
        string idempotencyKey,
        string reason,
        string requestedBy)
    {
        var (_, tools) = CreateWithRealGate();

        var json = await tools.FlagTransferForRetryAsync(null, transferId, idempotencyKey, reason, requestedBy);
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.Equal("ValidationError", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task FlagTransferForRetryAsync_BlocksSettledTransfer_WithoutInvokingConfirmationGate()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var gate = new StubConfirmationGate(new RetryConfirmationOutcome(true, "Approved", "McpElicitation", null, "ok"));
        var tools = new LedgerRemediationTools(repo, gate, NullLogger<LedgerRemediationTools>.Instance);

        var json = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-90127",
            "retry-90127-1",
            "Attempting to retry a settled transfer for test.",
            "uzoma.sre");

        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.Equal("Ineligible", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(0, gate.CallCount);
        Assert.Empty(await repo.ListRetryFlagsAsync());
    }

    [Fact]
    public async Task FlagTransferForRetryAsync_RequiresTsqConfirmation_ForDebitedUnknownTransfer()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var gate = new StubConfirmationGate(new RetryConfirmationOutcome(true, "Approved", "McpElicitation", "TSQ verified", "ok"));
        var tools = new LedgerRemediationTools(repo, gate, NullLogger<LedgerRemediationTools>.Instance);

        var blockedJson = await tools.FlagTransferForRetryAsync(
            null,
            "NIP-20261208-88412",
            "retry-88412-no-tsq",
            "Gateway timed out after debit; trying retry.",
            "uzoma.sre",
            tsqConfirmedUnsettled: false);

        using (var blockedDoc = JsonDocument.Parse(blockedJson))
        {
            Assert.Equal("Ineligible", blockedDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(0, gate.CallCount);
        }

        var allowedJson = await tools.FlagTransferForRetryAsync(
            null,
            "NIP-20261208-88412",
            "retry-88412-tsq-ok",
            "TSQ confirmed unsettled after 504 timeout.",
            "uzoma.sre",
            tsqConfirmedUnsettled: true);

        using var allowedDoc = JsonDocument.Parse(allowedJson);
        Assert.Equal("Flagged", allowedDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, gate.CallCount);
        Assert.Equal("McpElicitation", allowedDoc.RootElement.GetProperty("confirmationMethod").GetString());
        Assert.Equal("TSQ verified", allowedDoc.RootElement.GetProperty("retryFlag").GetProperty("approverNote").GetString());
    }

    [Fact]
    public async Task FlagTransferForRetryAsync_DoesNotWrite_WhenConfirmationDeclined()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var gate = new StubConfirmationGate(new RetryConfirmationOutcome(false, "Declined", "McpElicitation", null, "Operator cancelled"));
        var tools = new LedgerRemediationTools(repo, gate, NullLogger<LedgerRemediationTools>.Instance);

        var json = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "retry-99410-decline",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre");

        using var doc = JsonDocument.Parse(json);
        Assert.Equal("Declined", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(1, gate.CallCount);
        Assert.Equal(0, (await repo.GetStatsAsync()).RetryFlagCount);
    }

    [Fact]
    public async Task FlagTransferForRetryAsync_RealGateFallback_RequiresExactConfirmationCode()
    {
        var (repo, tools) = CreateWithRealGate();

        var missingCodeJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "retry-99410-001",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre");

        using (var doc = JsonDocument.Parse(missingCodeJson))
        {
            Assert.Equal("ConfirmationRequired", doc.RootElement.GetProperty("status").GetString());
            Assert.Contains("CONFIRM-TXN-99410", doc.RootElement.GetProperty("message").GetString(), StringComparison.Ordinal);
        }

        var wrongCodeJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "retry-99410-001",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre",
            explicitHumanConfirmed: true,
            confirmationCode: "WRONG-CODE");

        using (var doc = JsonDocument.Parse(wrongCodeJson))
        {
            Assert.Equal("ConfirmationRequired", doc.RootElement.GetProperty("status").GetString());
        }

        Assert.Equal(0, (await repo.GetStatsAsync()).RetryFlagCount);

        var okJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "retry-99410-001",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre",
            explicitHumanConfirmed: true,
            confirmationCode: "CONFIRM-TXN-99410");

        using var okDoc = JsonDocument.Parse(okJson);
        Assert.Equal("Flagged", okDoc.RootElement.GetProperty("status").GetString());
        Assert.Equal("ExplicitConfirmationCode", okDoc.RootElement.GetProperty("confirmationMethod").GetString());
        Assert.Equal(1, (await repo.GetStatsAsync()).RetryFlagCount);
    }

    [Fact]
    public async Task FlagTransferForRetryAsync_HandlesReplayConflictAndAlreadyFlagged()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var gate = new StubConfirmationGate(new RetryConfirmationOutcome(true, "Approved", "McpElicitation", null, "ok"));
        var tools = new LedgerRemediationTools(repo, gate, NullLogger<LedgerRemediationTools>.Instance);

        var firstJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "idem-retry-1",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre");

        string? firstTicket;
        using (var firstDoc = JsonDocument.Parse(firstJson))
        {
            Assert.Equal("Flagged", firstDoc.RootElement.GetProperty("status").GetString());
            firstTicket = firstDoc.RootElement.GetProperty("retryFlag").GetProperty("ticketId").GetString();
        }

        var replayJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "idem-retry-1",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre");

        using (var replayDoc = JsonDocument.Parse(replayJson))
        {
            Assert.Equal("IdempotentReplay", replayDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(firstTicket, replayDoc.RootElement.GetProperty("retryFlag").GetProperty("ticketId").GetString());
            Assert.Equal(1, gate.CallCount);
        }

        var conflictJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "idem-retry-1",
            "Different justification text on reused key.",
            "uzoma.sre");

        using (var conflictDoc = JsonDocument.Parse(conflictJson))
        {
            Assert.Equal("IdempotencyConflict", conflictDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(1, gate.CallCount);
        }

        var alreadyJson = await tools.FlagTransferForRetryAsync(
            null,
            "TXN-99410",
            "idem-retry-2",
            "Deadlock rolled back cleanly before debit.",
            "uzoma.sre");

        using (var alreadyDoc = JsonDocument.Parse(alreadyJson))
        {
            Assert.Equal("AlreadyFlagged", alreadyDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(1, gate.CallCount);
        }

        var listJson = await tools.ListRetryFlagsAsync();
        using var listDoc = JsonDocument.Parse(listJson);
        Assert.Equal(1, listDoc.RootElement.GetProperty("totalFlags").GetInt32());
    }
}
