using System.ComponentModel;
using ModelContextProtocol.Server;

namespace LedgerDiagnostics.McpServer.Prompts;

[McpServerPromptType]
public sealed class LedgerTriagePrompts
{
    [McpServerPrompt(
        Name = "triage_failed_transfer",
        Title = "Triage Failed Core Banking Transfer")]
    [Description("Guided SRE workflow for diagnosing a failed or timed-out core banking transfer before taking remediation action.")]
    public static string TriageFailedTransfer(
        [Description("Transfer reference ID or idempotency key to investigate.")]
        string transferId)
    {
        var id = string.IsNullOrWhiteSpace(transferId) ? "<TRANSFER_ID>" : transferId.Trim();
        return $"""
            You are a senior fintech SRE investigating transfer '{id}'.

            Follow this diagnostic order strictly using the MCP tools:
            1. Call `lookup_transfer_status` for '{id}' to inspect ledger status, settlement status, amount, and failure code.
            2. Call `get_transfer_retry_history` for '{id}' to check for HTTP 409 payload-hash mismatches or repeated timeouts.
            3. Call `get_channel_health_summary` for the affected channel to determine whether this is an isolated failure or a systemic outage.
            4. Summarize root cause, customer/ledger impact, and double-debit risk clearly.
            5. Only propose calling `flag_transfer_for_retry` if the transfer is eligible (never for Settled/Posted transfers or 409 payload mismatches). For Debited + Unknown settlement (e.g., HTTP-504), require TSQ confirmation first and always wait for explicit human confirmation before writing.
            """;
    }
}
