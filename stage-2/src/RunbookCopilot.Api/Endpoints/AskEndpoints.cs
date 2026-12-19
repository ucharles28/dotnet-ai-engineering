using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Rag;
using RunbookCopilot.Api.Search;

namespace RunbookCopilot.Api.Endpoints;

/// <summary>
/// Minimal API route registrations for grounded RAG Q&amp;A (buffered JSON and SSE streaming).
/// </summary>
public static class AskEndpoints
{
    private const int MaxQuestionLength = 2_000;

    public static IEndpointRouteBuilder MapAskEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/ask");

        group.MapPost("", AskBufferedAsync)
            .WithName("AskRunbooks");

        group.MapPost("/stream", AskStream)
            .WithName("AskRunbooksStream");

        return app;
    }

    private static async Task<IResult> AskBufferedAsync(
        AskRunbookRequest request,
        RunbookQaService qaService,
        CancellationToken cancellationToken)
    {
        if (ValidateAskRequest(request) is { } validationError)
        {
            return validationError;
        }

        var response = await qaService.AskAsync(request, cancellationToken);
        return TypedResults.Ok(response);
    }

    private static IResult AskStream(
        AskRunbookRequest request,
        RunbookQaService qaService,
        CancellationToken cancellationToken)
    {
        if (ValidateAskRequest(request) is { } validationError)
        {
            return validationError;
        }

        return TypedResults.ServerSentEvents(qaService.AskStreamAsync(request, cancellationToken));
    }

    private static IResult? ValidateAskRequest(AskRunbookRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Question)] = ["Question must not be empty."]
            });
        }

        if (request.Question.Length > MaxQuestionLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Question)] = [$"Question exceeds the {MaxQuestionLength} character limit."]
            });
        }

        if (!RunbookSearchService.IsSupportedMode(request.Mode))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Mode)] = ["Mode must be Hybrid, Semantic, or Keyword."]
            });
        }

        return null;
    }
}
