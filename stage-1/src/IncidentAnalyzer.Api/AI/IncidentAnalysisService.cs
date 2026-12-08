using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Api.AI;

public enum StructuredAnalysisStatus
{
    Success,
    ParseFailed,
    ValidationFailed
}

public sealed record StructuredAnalysisOutcome(
    StructuredAnalysisStatus Status,
    AnalyzeIncidentResponse? Response,
    string? FailureReason,
    IReadOnlyList<string> ValidationErrors,
    AnalysisMetadata Metadata);

/// <summary>
/// Extracts strongly typed <see cref="IncidentRecord"/> instances from raw logs and applies deterministic validation.
/// </summary>
public sealed class IncidentAnalysisService(
    IChatClient chatClient,
    IOptions<AiOptions> aiOptions,
    ILogger<IncidentAnalysisService> logger)
{
    private const int LogPreviewLength = 240;

    internal static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();

    public async Task<StructuredAnalysisOutcome> AnalyzeAsync(
        AnalyzeLogRequest request,
        CancellationToken cancellationToken)
    {
        var options = aiOptions.Value;
        var messages = IncidentPrompts.BuildStructuredAnalysisMessages(request);
        var chatOptions = options.ToChatOptions();

        var stopwatch = Stopwatch.StartNew();
        ChatResponse<IncidentRecord> response = await chatClient.GetResponseAsync<IncidentRecord>(
            messages,
            SerializerOptions,
            chatOptions,
            useJsonSchemaResponseFormat: true,
            cancellationToken);
        stopwatch.Stop();

        var metadata = new AnalysisMetadata(
            Provider: options.Provider,
            ModelId: string.IsNullOrWhiteSpace(response.ModelId) ? options.ModelId : response.ModelId,
            ElapsedMs: stopwatch.ElapsedMilliseconds,
            InputTokens: response.Usage?.InputTokenCount,
            OutputTokens: response.Usage?.OutputTokenCount,
            FinishReason: response.FinishReason?.Value);

        if (!response.TryGetResult(out var incident) || incident is null)
        {
            var rawText = response.Text ?? string.Empty;
            var preview = rawText.Length <= LogPreviewLength
                ? rawText
                : $"{rawText[..LogPreviewLength]}...";

            logger.LogWarning(
                "Structured extraction failed to deserialize into IncidentRecord (length={Length}, preview={Preview}).",
                rawText.Length,
                preview);

            return new StructuredAnalysisOutcome(
                Status: StructuredAnalysisStatus.ParseFailed,
                Response: null,
                FailureReason: "Model output could not be parsed into a valid IncidentRecord JSON payload.",
                ValidationErrors: [],
                Metadata: metadata);
        }

        var validation = IncidentValidator.Validate(incident);
        if (!validation.IsValid)
        {
            logger.LogWarning(
                "Structured IncidentRecord failed domain validation: {Errors}",
                string.Join("; ", validation.Errors));

            return new StructuredAnalysisOutcome(
                Status: StructuredAnalysisStatus.ValidationFailed,
                Response: null,
                FailureReason: "Extracted IncidentRecord failed domain validation checks.",
                ValidationErrors: validation.Errors,
                Metadata: metadata);
        }

        return new StructuredAnalysisOutcome(
            Status: StructuredAnalysisStatus.Success,
            Response: new AnalyzeIncidentResponse(validation.NormalizedIncident, validation.Warnings, metadata),
            FailureReason: null,
            ValidationErrors: [],
            Metadata: metadata);
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver()
        };
        jsonOptions.Converters.Add(new JsonStringEnumConverter());
        jsonOptions.MakeReadOnly();
        return jsonOptions;
    }
}
