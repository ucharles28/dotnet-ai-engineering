using System.ComponentModel;
using System.Text.Json;
using LedgerDiagnostics.McpServer.Data;
using ModelContextProtocol.Server;

namespace LedgerDiagnostics.McpServer.Resources;

[McpServerResourceType]
public sealed class LedgerResources(ILedgerDiagnosticsRepository repository)
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    [McpServerResource(
        UriTemplate = "ledger://channels/summary",
        Name = "channel_health_summary",
        Title = "Payment Channel Health Summary",
        MimeType = "application/json")]
    [Description("Live health snapshot of all core banking payment channels including error rates, P95 latency, and degraded alerts.")]
    public async Task<string> GetChannelsSummaryAsync(CancellationToken cancellationToken = default)
    {
        var channels = await repository.GetChannelHealthAsync(null, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            backend = repository.BackendName,
            channelCount = channels.Count,
            channels
        }, SerializerOptions);
    }

    [McpServerResource(
        UriTemplate = "ledger://suspense/pending",
        Name = "pending_suspense_transfers",
        Title = "Pending Suspense Transfers",
        MimeType = "application/json")]
    [Description("Snapshot of all unconfirmed, delayed, memo-hold, or suspense-pending transfers requiring TSQ or EOD reconciliation.")]
    public async Task<string> GetPendingSuspenseAsync(CancellationToken cancellationToken = default)
    {
        var transfers = await repository.ListPendingSuspenseTransfersAsync(0, null, 50, cancellationToken);
        return JsonSerializer.Serialize(new
        {
            backend = repository.BackendName,
            totalReturned = transfers.Count,
            transfers
        }, SerializerOptions);
    }
}
