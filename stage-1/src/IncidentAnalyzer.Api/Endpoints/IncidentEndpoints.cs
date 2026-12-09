using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Api.Endpoints;

/// <summary>
/// Minimal API route registrations for health checks and incident log analysis.
/// </summary>
public static class IncidentEndpoints
{
    private const int MaxRawLogLength = 20_000;

    public static IEndpointRouteBuilder MapIncidentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", (IOptions<AiOptions> options) =>
        {
            var ai = options.Value;
            var cacheBackend = !ai.CacheEnabled
                ? "Disabled"
                : string.IsNullOrWhiteSpace(ai.RedisConnectionString)
                    ? "Memory"
                    : "Redis";

            return TypedResults.Ok(new
            {
                status = "healthy",
                provider = ai.Provider,
                modelId = ai.ModelId,
                fallbackModelId = ai.FallbackModelId,
                cacheEnabled = ai.CacheEnabled,
                cacheBackend,
                timestampUtc = DateTimeOffset.UtcNow
            });
        })
        .WithName("HealthCheck");

        var incidents = app.MapGroup("/api/incidents");

        incidents.MapPost("/analyze", AnalyzeIncidentStructured)
            .WithName("AnalyzeIncidentStructured");

        incidents.MapPost("/analyze/stream", StreamIncidentAnalysis)
            .WithName("StreamIncidentAnalysis");

        incidents.MapPost("/investigate", InvestigateIncident)
            .WithName("InvestigateIncident");

        return app;
    }

    private static async Task<IResult> InvestigateIncident(
        AnalyzeLogRequest request,
        IncidentInvestigationService investigationService,
        CancellationToken cancellationToken)
    {
        if (ValidateAnalyzeRequest(request) is { } validationError)
        {
            return validationError;
        }

        var outcome = await investigationService.InvestigateAsync(request, cancellationToken);

        return outcome.Status switch
        {
            StructuredAnalysisStatus.Success => TypedResults.Ok(outcome.Response),
            StructuredAnalysisStatus.ParseFailed or StructuredAnalysisStatus.ValidationFailed => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Tool-backed incident investigation failed",
                detail: outcome.FailureReason,
                extensions: new Dictionary<string, object?>
                {
                    ["failureStatus"] = outcome.Status.ToString(),
                    ["errors"] = outcome.ValidationErrors,
                    ["toolCalls"] = outcome.ToolCalls,
                    ["metadata"] = outcome.Metadata
                }),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static async Task<IResult> AnalyzeIncidentStructured(
        AnalyzeLogRequest request,
        IncidentAnalysisService analysisService,
        CancellationToken cancellationToken)
    {
        if (ValidateAnalyzeRequest(request) is { } validationError)
        {
            return validationError;
        }

        var outcome = await analysisService.AnalyzeAsync(request, cancellationToken);

        return outcome.Status switch
        {
            StructuredAnalysisStatus.Success => TypedResults.Ok(outcome.Response),
            StructuredAnalysisStatus.ParseFailed or StructuredAnalysisStatus.ValidationFailed => TypedResults.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Structured incident extraction failed",
                detail: outcome.FailureReason,
                extensions: new Dictionary<string, object?>
                {
                    ["failureStatus"] = outcome.Status.ToString(),
                    ["errors"] = outcome.ValidationErrors,
                    ["metadata"] = outcome.Metadata
                }),
            _ => TypedResults.Problem(statusCode: StatusCodes.Status500InternalServerError)
        };
    }

    private static IResult StreamIncidentAnalysis(
        AnalyzeLogRequest request,
        IChatClient chatClient,
        IOptions<AiOptions> aiOptions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (ValidateAnalyzeRequest(request) is { } validationError)
        {
            return validationError;
        }

        var logger = loggerFactory.CreateLogger("IncidentAnalyzer.Stream");
        return TypedResults.ServerSentEvents(
            StreamEventsAsync(request, chatClient, aiOptions.Value, logger, cancellationToken));
    }

    private static IResult? ValidateAnalyzeRequest(AnalyzeLogRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.RawLog))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.RawLog)] = ["RawLog must not be empty."]
            });
        }

        if (request.RawLog.Length > MaxRawLogLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.RawLog)] = [$"RawLog exceeds the {MaxRawLogLength} character limit."]
            });
        }

        return null;
    }

    private static async IAsyncEnumerable<SseItem<object>> StreamEventsAsync(
        AnalyzeLogRequest request,
        IChatClient chatClient,
        AiOptions aiOptions,
        ILogger logger,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var messages = IncidentPrompts.BuildStreamingAnalysisMessages(request);
        var chatOptions = aiOptions.ToChatOptions();

        var sequence = 0;
        long? inputTokens = null;
        long? outputTokens = null;
        string activeModel = aiOptions.ModelId;

        await using var enumerator = chatClient
            .GetStreamingResponseAsync(messages, chatOptions, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    break;
                }

                update = enumerator.Current;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("SSE incident stream cancelled by client after {ElapsedMs} ms.", stopwatch.ElapsedMilliseconds);
                yield break;
            }

            if (!string.IsNullOrWhiteSpace(update.ModelId))
            {
                activeModel = update.ModelId;
            }

            var usage = update.Contents.OfType<UsageContent>().LastOrDefault()?.Details;
            if (usage is not null)
            {
                inputTokens = usage.InputTokenCount ?? inputTokens;
                outputTokens = usage.OutputTokenCount ?? outputTokens;
            }

            if (!string.IsNullOrEmpty(update.Text))
            {
                sequence++;
                yield return new SseItem<object>(new StreamTokenEvent(update.Text, sequence), eventType: "token")
                {
                    EventId = sequence.ToString()
                };
            }
        }

        stopwatch.Stop();
        yield return new SseItem<object>(
            new StreamCompletedEvent(
                aiOptions.Provider,
                activeModel,
                stopwatch.ElapsedMilliseconds,
                inputTokens,
                outputTokens),
            eventType: "completed")
        {
            EventId = (sequence + 1).ToString()
        };
    }
}
