using System.Diagnostics;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Domain;
using IncidentAnalyzer.Api.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Api.AI;

public sealed record InvestigationOutcome(
    StructuredAnalysisStatus Status,
    InvestigateIncidentResponse? Response,
    string? FailureReason,
    IReadOnlyList<string> ValidationErrors,
    IReadOnlyList<ToolCallAuditEntry> ToolCalls,
    AnalysisMetadata Metadata);

/// <summary>
/// Executes a two-phase incident investigation: (1) read-only ledger tool calling via
/// <see cref="FunctionInvokingChatClient"/>, followed by (2) validated structured <see cref="IncidentRecord"/> synthesis.
/// </summary>
public sealed class IncidentInvestigationService(
    IChatClient chatClient,
    LedgerDiagnosticTools diagnosticTools,
    IOptions<AiOptions> aiOptions,
    ILogger<IncidentInvestigationService> logger)
{
    private const int LogPreviewLength = 240;

    public async Task<InvestigationOutcome> InvestigateAsync(
        AnalyzeLogRequest request,
        CancellationToken cancellationToken)
    {
        var options = aiOptions.Value;
        var session = diagnosticTools.CreateSession();
        var stopwatch = Stopwatch.StartNew();

        // Phase 1: Tool-assisted investigation (no JSON ResponseFormat so tool calling works across all providers).
        var toolMessages = IncidentPrompts.BuildInvestigationToolMessages(request);
        var toolOptions = options.ToChatOptions();
        toolOptions.Tools = [.. session.Tools];

        ChatResponse toolResponse = await chatClient.GetResponseAsync(toolMessages, toolOptions, cancellationToken);
        var investigationSummary = string.IsNullOrWhiteSpace(toolResponse.Text)
            ? "No narrative summary returned from tool-calling phase."
            : toolResponse.Text.Trim();

        // Phase 2: Structured synthesis grounded in both raw log and verified tool findings.
        var synthesisMessages = IncidentPrompts.BuildStructuredSynthesisMessages(
            request,
            investigationSummary,
            session.AuditLog);
        var structuredOptions = options.ToChatOptions();

        ChatResponse<IncidentRecord> structuredResponse = await chatClient.GetResponseAsync<IncidentRecord>(
            synthesisMessages,
            IncidentAnalysisService.SerializerOptions,
            structuredOptions,
            useJsonSchemaResponseFormat: true,
            cancellationToken);

        stopwatch.Stop();

        var metadata = BuildCombinedMetadata(options, stopwatch.ElapsedMilliseconds, toolResponse, structuredResponse);

        if (!structuredResponse.TryGetResult(out var incident) || incident is null)
        {
            var rawText = structuredResponse.Text ?? string.Empty;
            var preview = rawText.Length <= LogPreviewLength
                ? rawText
                : $"{rawText[..LogPreviewLength]}...";

            logger.LogWarning(
                "Investigation structured synthesis failed to parse (length={Length}, preview={Preview}).",
                rawText.Length,
                preview);

            return new InvestigationOutcome(
                Status: StructuredAnalysisStatus.ParseFailed,
                Response: null,
                FailureReason: "Model output could not be parsed into a valid IncidentRecord JSON payload.",
                ValidationErrors: [],
                ToolCalls: session.AuditLog,
                Metadata: metadata);
        }

        var validation = IncidentValidator.Validate(incident);
        if (!validation.IsValid)
        {
            logger.LogWarning(
                "Investigation IncidentRecord failed validation: {Errors}",
                string.Join("; ", validation.Errors));

            return new InvestigationOutcome(
                Status: StructuredAnalysisStatus.ValidationFailed,
                Response: null,
                FailureReason: "Extracted IncidentRecord failed domain validation checks.",
                ValidationErrors: validation.Errors,
                ToolCalls: session.AuditLog,
                Metadata: metadata);
        }

        var payload = new InvestigateIncidentResponse(
            Incident: validation.NormalizedIncident,
            InvestigationSummary: investigationSummary,
            ToolCalls: session.AuditLog,
            ValidationWarnings: validation.Warnings,
            Metadata: metadata);

        return new InvestigationOutcome(
            Status: StructuredAnalysisStatus.Success,
            Response: payload,
            FailureReason: null,
            ValidationErrors: [],
            ToolCalls: session.AuditLog,
            Metadata: metadata);
    }

    private static AnalysisMetadata BuildCombinedMetadata(
        AiOptions options,
        long elapsedMs,
        ChatResponse phase1,
        ChatResponse<IncidentRecord> phase2)
    {
        var inputTokens = SumNullable(phase1.Usage?.InputTokenCount, phase2.Usage?.InputTokenCount);
        var outputTokens = SumNullable(phase1.Usage?.OutputTokenCount, phase2.Usage?.OutputTokenCount);
        var modelId = !string.IsNullOrWhiteSpace(phase2.ModelId)
            ? phase2.ModelId
            : !string.IsNullOrWhiteSpace(phase1.ModelId)
                ? phase1.ModelId
                : options.ModelId;

        return new AnalysisMetadata(
            Provider: options.Provider,
            ModelId: modelId,
            ElapsedMs: elapsedMs,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            FinishReason: phase2.FinishReason?.Value);
    }

    private static long? SumNullable(long? a, long? b) =>
        a.HasValue || b.HasValue ? (a ?? 0) + (b ?? 0) : null;
}
