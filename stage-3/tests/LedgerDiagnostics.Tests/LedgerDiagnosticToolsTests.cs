using System.Text.Json;
using LedgerDiagnostics.McpServer.Data;
using LedgerDiagnostics.McpServer.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace LedgerDiagnostics.Tests;

public sealed class LedgerDiagnosticToolsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static LedgerDiagnosticTools CreateTools() =>
        new(new InMemoryLedgerRepository(() => FixedNow), NullLogger<LedgerDiagnosticTools>.Instance);

    [Fact]
    public async Task LookupTransferStatusAsync_ReturnsFoundPayload_ForValidTransfer()
    {
        var tools = CreateTools();

        var json = await tools.LookupTransferStatusAsync("NIP-20261208-88412");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("valid").GetBoolean());
        Assert.True(root.GetProperty("found").GetBoolean());
        Assert.Equal("HTTP-504", root.GetProperty("transfer").GetProperty("failureCode").GetString());
        Assert.Contains("TSQ", root.GetProperty("guidance").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LookupTransferStatusAsync_ReturnsNotFound_ForUnknownId()
    {
        var tools = CreateTools();

        var json = await tools.LookupTransferStatusAsync("TXN-DOES-NOT-EXIST");
        using var doc = JsonDocument.Parse(json);

        Assert.True(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("found").GetBoolean());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("' OR 1=1 --")]
    [InlineData("TXN; DROP TABLE transfers;")]
    public async Task LookupTransferStatusAsync_RejectsInvalidIdentifiers(string badInput)
    {
        var tools = CreateTools();

        var json = await tools.LookupTransferStatusAsync(badInput);
        using var doc = JsonDocument.Parse(json);

        Assert.False(doc.RootElement.GetProperty("valid").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("found").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("error").GetString()));
    }

    [Fact]
    public async Task GetTransferRetryHistoryAsync_SurfacesPayloadMismatches()
    {
        var tools = CreateTools();

        var json = await tools.GetTransferRetryHistoryAsync("TXN-90127");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("valid").GetBoolean());
        Assert.True(root.GetProperty("found").GetBoolean());
        Assert.Equal(4, root.GetProperty("attemptCount").GetInt32());
        Assert.Equal(3, root.GetProperty("payloadMismatchCount").GetInt32());
    }

    [Fact]
    public async Task GetChannelHealthSummaryAsync_ReturnsAllOrFilteredChannels()
    {
        var tools = CreateTools();

        var allJson = await tools.GetChannelHealthSummaryAsync();
        using (var allDoc = JsonDocument.Parse(allJson))
        {
            Assert.True(allDoc.RootElement.GetProperty("valid").GetBoolean());
            Assert.Equal(4, allDoc.RootElement.GetProperty("channelCount").GetInt32());
        }

        var filteredJson = await tools.GetChannelHealthSummaryAsync("NIP-Outward");
        using var filteredDoc = JsonDocument.Parse(filteredJson);
        Assert.Equal(1, filteredDoc.RootElement.GetProperty("channelCount").GetInt32());
        Assert.Equal("Degraded", filteredDoc.RootElement.GetProperty("channels")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task ListPendingSuspenseTransfersAsync_ClampsBoundsAndReturnsOldestFirst()
    {
        var tools = CreateTools();

        var json = await tools.ListPendingSuspenseTransfersAsync(minAgeMinutes: -10, channel: null, limit: 999);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.GetProperty("valid").GetBoolean());
        Assert.Equal(0, root.GetProperty("minAgeMinutes").GetInt32());
        Assert.Equal(50, root.GetProperty("limit").GetInt32());
        Assert.Equal(3, root.GetProperty("totalReturned").GetInt32());
        Assert.Equal("NIP-20261208-91005", root.GetProperty("transfers")[0].GetProperty("transferId").GetString());
    }
}
