using System.Text.Json;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Prompts;
using LedgerDiagnostics.McpServer.Resources;

namespace LedgerDiagnostics.Tests;

public sealed class LedgerResourcesAndPromptsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task LedgerResources_ReturnsChannelsAndPendingSuspenseSnapshots()
    {
        var repo = new InMemoryLedgerRepository(() => FixedNow);
        var resources = new LedgerResources(repo);

        var channelsJson = await resources.GetChannelsSummaryAsync();
        using (var channelsDoc = JsonDocument.Parse(channelsJson))
        {
            Assert.Equal(4, channelsDoc.RootElement.GetProperty("channelCount").GetInt32());
        }

        var suspenseJson = await resources.GetPendingSuspenseAsync();
        using var suspenseDoc = JsonDocument.Parse(suspenseJson);
        Assert.Equal(3, suspenseDoc.RootElement.GetProperty("totalReturned").GetInt32());
    }

    [Fact]
    public void LedgerTriagePrompts_IncludesTransferIdAndToolWorkflow()
    {
        var prompt = LedgerTriagePrompts.TriageFailedTransfer("NIP-20261208-88412");

        Assert.Contains("NIP-20261208-88412", prompt, StringComparison.Ordinal);
        Assert.Contains("lookup_transfer_status", prompt, StringComparison.Ordinal);
        Assert.Contains("get_transfer_retry_history", prompt, StringComparison.Ordinal);
        Assert.Contains("get_channel_health_summary", prompt, StringComparison.Ordinal);
        Assert.Contains("flag_transfer_for_retry", prompt, StringComparison.Ordinal);
    }
}
