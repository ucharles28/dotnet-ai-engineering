using System.Text.Json;
using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Domain;
using IncidentAnalyzer.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Tests;

public sealed class IncidentAnalysisServiceTests
{
    [Fact]
    public async Task AnalyzeAsync_ReturnsSuccess_WhenModelReturnsValidJson()
    {
        var fakeClient = new FakeChatClient();
        var expected = new IncidentRecord(
            ErrorCategory: ErrorCategory.UpstreamTimeout,
            Severity: Severity.High,
            AffectedChannel: AffectedChannel.NipOutward,
            RootCauseSummary: "NIBSS outward FundTransferSingleCredit returned HTTP 504.",
            CustomerAndLedgerImpact: "Account debited 245,000 NGN with UNKNOWN settlement status.",
            SuggestedAction: "Run TSQ for NIP-20261208-88412 before any reversal.",
            RequiresHumanReview: false,
            Confidence: 0.94,
            ReferencedTransactionIds: ["TXN-88412", "NIP-20261208-88412"]);

        fakeClient.EnqueueResponse(
            JsonSerializer.Serialize(expected, IncidentAnalysisService.SerializerOptions),
            modelId: "gemini-3.6-flash",
            inputTokens: 320,
            outputTokens: 140);

        var service = CreateService(fakeClient);
        var outcome = await service.AnalyzeAsync(
            new AnalyzeLogRequest("ERROR [TXN-88412] HTTP 504 Gateway Timeout.", "NIP-Outward"),
            CancellationToken.None);

        Assert.Equal(StructuredAnalysisStatus.Success, outcome.Status);
        Assert.NotNull(outcome.Response);
        Assert.Equal(ErrorCategory.UpstreamTimeout, outcome.Response.Incident.ErrorCategory);
        Assert.True(outcome.Response.Incident.RequiresHumanReview); // Enforced by IncidentValidator for High severity
        Assert.Single(outcome.Response.ValidationWarnings);
        Assert.Equal(320, outcome.Metadata.InputTokens);
        Assert.Equal(140, outcome.Metadata.OutputTokens);
    }

    [Fact]
    public async Task AnalyzeAsync_ReturnsParseFailed_WhenModelReturnsMalformedJson()
    {
        var fakeClient = new FakeChatClient();
        fakeClient.EnqueueResponse("{ truncated json");

        var service = CreateService(fakeClient);
        var outcome = await service.AnalyzeAsync(
            new AnalyzeLogRequest("ERROR [TXN-88412] HTTP 504"),
            CancellationToken.None);

        Assert.Equal(StructuredAnalysisStatus.ParseFailed, outcome.Status);
        Assert.Null(outcome.Response);
        Assert.NotNull(outcome.FailureReason);
    }

    [Fact]
    public async Task AnalyzeAsync_ReturnsValidationFailed_WhenConfidenceOutOfRange()
    {
        var fakeClient = new FakeChatClient();
        var invalid = new IncidentRecord(
            ErrorCategory: ErrorCategory.SwitchDecline,
            Severity: Severity.Medium,
            AffectedChannel: AffectedChannel.PosAcquiring,
            RootCauseSummary: "Short",
            CustomerAndLedgerImpact: "Declined",
            SuggestedAction: "Check",
            RequiresHumanReview: false,
            Confidence: 1.8,
            ReferencedTransactionIds: []);

        fakeClient.EnqueueResponse(JsonSerializer.Serialize(invalid, IncidentAnalysisService.SerializerOptions));

        var service = CreateService(fakeClient);
        var outcome = await service.AnalyzeAsync(
            new AnalyzeLogRequest("ERROR [TXN-77204] DE39=91"),
            CancellationToken.None);

        Assert.Equal(StructuredAnalysisStatus.ValidationFailed, outcome.Status);
        Assert.Null(outcome.Response);
        Assert.Equal(3, outcome.ValidationErrors.Count);
    }

    private static IncidentAnalysisService CreateService(FakeChatClient fakeClient)
    {
        var options = Options.Create(new AiOptions
        {
            Provider = "Fake",
            ModelId = "gemini-3.6-flash"
        });

        return new IncidentAnalysisService(fakeClient, options, NullLogger<IncidentAnalysisService>.Instance);
    }
}
