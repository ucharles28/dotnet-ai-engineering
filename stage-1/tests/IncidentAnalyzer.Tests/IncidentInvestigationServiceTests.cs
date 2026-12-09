using System.Text.Json;
using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Domain;
using IncidentAnalyzer.Api.Tools;
using IncidentAnalyzer.Tests.Fakes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Tests;

public sealed class IncidentInvestigationServiceTests
{
    [Fact]
    public async Task InvestigateAsync_ExecutesReadOnlyTools_AndReflectsConfirmedSettlement()
    {
        var fakeClient = new FakeChatClient();

        // Phase 1, Turn 1: model requests 3 diagnostic tools.
        fakeClient.EnqueueResponse(new ChatResponse(new ChatMessage(ChatRole.Assistant,
        [
            new FunctionCallContent("c1", "LookupTransferById", new Dictionary<string, object?> { ["transferId"] = "TXN-88412" }),
            new FunctionCallContent("c2", "GetTransferRetryHistory", new Dictionary<string, object?> { ["transferId"] = "TXN-88412" }),
            new FunctionCallContent("c3", "GetChannelErrorSummary", new Dictionary<string, object?> { ["channel"] = "NIP-Outward" })
        ]))
        {
            ModelId = "gemini-3.6-flash",
            FinishReason = ChatFinishReason.ToolCalls,
            Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 40 }
        });

        // Phase 1, Turn 2: model summarizes after inspecting real tool results.
        fakeClient.EnqueueHandler((messages, _) =>
        {
            var results = messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToList();
            Assert.Equal(3, results.Count);
            Assert.Contains(results, r => (r.Result?.ToString() ?? string.Empty).Contains("ConfirmedCredited", StringComparison.Ordinal));

            return new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                "Ledger confirms TXN-88412 is ConfirmedCredited via delayed NIBSS TSQ; do not reverse."))
            {
                ModelId = "gemini-3.6-flash",
                FinishReason = ChatFinishReason.Stop,
                Usage = new UsageDetails { InputTokenCount = 200, OutputTokenCount = 60 }
            };
        });

        // Phase 2: structured synthesis JSON grounded in Phase 1 findings.
        var synthesized = new IncidentRecord(
            ErrorCategory: ErrorCategory.UpstreamTimeout,
            Severity: Severity.Medium,
            AffectedChannel: AffectedChannel.NipOutward,
            RootCauseSummary: "Outbound NIBSS transfer timed out initially, but delayed TSQ confirmed beneficiary credit.",
            CustomerAndLedgerImpact: "Account ****4821 debited 245,000 NGN and beneficiary credit is ConfirmedCredited.",
            SuggestedAction: "Do NOT reverse TXN-88412; reconcile and close using TSQ session confirmation.",
            RequiresHumanReview: true,
            Confidence: 0.97,
            ReferencedTransactionIds: ["TXN-88412", "NIP-20261208-88412"]);

        fakeClient.EnqueueResponse(
            JsonSerializer.Serialize(synthesized, IncidentAnalysisService.SerializerOptions),
            modelId: "gemini-3.6-flash",
            inputTokens: 250,
            outputTokens: 110);

        IChatClient pipeline = new ChatClientBuilder(fakeClient)
            .UseFunctionInvocation(configure: c => c.MaximumIterationsPerRequest = 5)
            .Build();

        var tools = new LedgerDiagnosticTools(new MockLedgerStore(), NullLogger<LedgerDiagnosticTools>.Instance);
        var options = Options.Create(new AiOptions { Provider = "Fake", ModelId = "gemini-3.6-flash" });
        var service = new IncidentInvestigationService(pipeline, tools, options, NullLogger<IncidentInvestigationService>.Instance);

        var outcome = await service.InvestigateAsync(
            new AnalyzeLogRequest("ERROR [TXN-88412] HTTP 504 Gateway Timeout. Settlement status UNKNOWN.", "NIP-Outward"),
            CancellationToken.None);

        Assert.Equal(StructuredAnalysisStatus.Success, outcome.Status);
        Assert.NotNull(outcome.Response);
        Assert.Equal(3, outcome.ToolCalls.Count);
        Assert.All(outcome.ToolCalls, tc => Assert.Equal("Found", tc.Outcome));
        Assert.Contains("Do NOT reverse", outcome.Response.Incident.SuggestedAction);
        Assert.Equal(550, outcome.Metadata.InputTokens);
        Assert.Equal(210, outcome.Metadata.OutputTokens);
    }

    [Fact]
    public async Task LedgerDiagnosticTools_RejectsBlankOrOversizedArguments_AndAuditsOutcome()
    {
        var tools = new LedgerDiagnosticTools(new MockLedgerStore(), NullLogger<LedgerDiagnosticTools>.Instance);
        var session = tools.CreateSession();
        var lookupTool = Assert.IsAssignableFrom<AIFunction>(session.Tools[0]);

        var blankResult = await lookupTool.InvokeAsync(new AIFunctionArguments { ["transferId"] = "   " });
        var oversizedResult = await lookupTool.InvokeAsync(new AIFunctionArguments { ["transferId"] = new string('A', 100) });

        Assert.Contains("must not be empty", blankResult?.ToString() ?? string.Empty);
        Assert.Contains("exceeds", oversizedResult?.ToString() ?? string.Empty);
        Assert.Equal(2, session.AuditLog.Count);
        Assert.All(session.AuditLog, entry => Assert.Equal("InvalidArgument", entry.Outcome));
    }
}
