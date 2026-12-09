using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using IncidentAnalyzer.Api.Domain;
using Microsoft.Extensions.AI;

namespace IncidentAnalyzer.Api.Tools;

/// <summary>
/// Per-request bundle of read-only <see cref="AITool"/> instances paired with an audit log of tool invocations.
/// </summary>
public sealed record LedgerToolSession(
    IReadOnlyList<AITool> Tools,
    IReadOnlyList<ToolCallAuditEntry> AuditLog);

/// <summary>
/// Creates strictly read-only ledger diagnostic tools backed by <see cref="MockLedgerStore"/>.
/// </summary>
public sealed class LedgerDiagnosticTools(
    MockLedgerStore store,
    ILogger<LedgerDiagnosticTools> logger)
{
    private const int MaxToolArgumentLength = 64;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public LedgerToolSession CreateSession()
    {
        var auditLog = new List<ToolCallAuditEntry>();

        AITool[] tools =
        [
            AIFunctionFactory.Create(
                ([Description("Transfer ID, external reference, or idempotency key from the log (e.g. TXN-88412, NIP-20261208-88412, idem-77a9c1)")] string transferId) =>
                    ExecuteTool(
                        "LookupTransferById",
                        new Dictionary<string, string> { ["transferId"] = transferId ?? string.Empty },
                        auditLog,
                        () => LookupTransfer(transferId)),
                name: "LookupTransferById",
                description: "Looks up the authoritative ledger debit and upstream settlement status for a transfer ID, external reference, or idempotency key."),

            AIFunctionFactory.Create(
                ([Description("Transfer ID or reference to inspect retry and TSQ reconciliation history (e.g. TXN-88412)")] string transferId) =>
                    ExecuteTool(
                        "GetTransferRetryHistory",
                        new Dictionary<string, string> { ["transferId"] = transferId ?? string.Empty },
                        auditLog,
                        () => LookupRetryHistory(transferId)),
                name: "GetTransferRetryHistory",
                description: "Returns chronological retry attempts, TSQ checks, and idempotency rejection events for a transfer."),

            AIFunctionFactory.Create(
                ([Description("Payment channel name (e.g. NIP-Outward, MobileBanking, POS-Acquiring)")] string channel) =>
                    ExecuteTool(
                        "GetChannelErrorSummary",
                        new Dictionary<string, string> { ["channel"] = channel ?? string.Empty },
                        auditLog,
                        () => LookupChannelHealth(channel)),
                name: "GetChannelErrorSummary",
                description: "Returns current error rate, P95 latency, and active operational alerts for a payment channel.")
        ];

        return new LedgerToolSession(tools, auditLog);
    }

    private string ExecuteTool(
        string toolName,
        IReadOnlyDictionary<string, string> arguments,
        List<ToolCallAuditEntry> auditLog,
        Func<(string Outcome, object Payload)> action)
    {
        var stopwatch = Stopwatch.StartNew();
        var (outcome, payload) = action();
        stopwatch.Stop();

        lock (auditLog)
        {
            auditLog.Add(new ToolCallAuditEntry(toolName, arguments, outcome, stopwatch.ElapsedMilliseconds));
        }

        logger.LogInformation(
            "Ledger diagnostic tool {ToolName} executed in {ElapsedMs} ms with outcome {Outcome}.",
            toolName,
            stopwatch.ElapsedMilliseconds,
            outcome);

        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private (string Outcome, object Payload) LookupTransfer(string? transferId)
    {
        if (ValidateInput(transferId, "transferId") is { } error)
        {
            return ("InvalidArgument", error);
        }

        var record = store.FindTransfer(transferId!);
        if (record is null)
        {
            return ("NotFound", new { found = false, query = transferId!.Trim(), message = "No matching transfer found in ledger." });
        }

        return ("Found", new { found = true, transfer = record });
    }

    private (string Outcome, object Payload) LookupRetryHistory(string? transferId)
    {
        if (ValidateInput(transferId, "transferId") is { } error)
        {
            return ("InvalidArgument", error);
        }

        var transfer = store.FindTransfer(transferId!);
        if (transfer is null)
        {
            return ("NotFound", new { found = false, query = transferId!.Trim(), attempts = Array.Empty<TransferRetryAttempt>() });
        }

        var attempts = store.GetRetryHistory(transfer.TransferId);
        return ("Found", new { found = true, transferId = transfer.TransferId, attempts });
    }

    private (string Outcome, object Payload) LookupChannelHealth(string? channel)
    {
        if (ValidateInput(channel, "channel") is { } error)
        {
            return ("InvalidArgument", error);
        }

        var snapshot = store.GetChannelHealth(channel!);
        if (snapshot is null)
        {
            return ("NotFound", new { found = false, channel = channel!.Trim(), message = "No channel metrics found." });
        }

        return ("Found", new { found = true, snapshot });
    }

    private static object? ValidateInput(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new { error = $"{fieldName} must not be empty." };
        }

        if (value.Trim().Length > MaxToolArgumentLength)
        {
            return new { error = $"{fieldName} exceeds {MaxToolArgumentLength} characters." };
        }

        return null;
    }
}
