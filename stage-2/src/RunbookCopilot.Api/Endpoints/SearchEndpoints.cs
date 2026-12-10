using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Search;

namespace RunbookCopilot.Api.Endpoints;

/// <summary>
/// Minimal API route registrations for hybrid runbook & postmortem search.
/// </summary>
public static class SearchEndpoints
{
    private const int MaxQueryLength = 2_000;

    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/search", SearchRunbooksAsync)
            .WithName("SearchRunbooks");

        return app;
    }

    private static async Task<IResult> SearchRunbooksAsync(
        HybridSearchRequest request,
        RunbookSearchService searchService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Query)] = ["Query must not be empty."]
            });
        }

        if (request.Query.Length > MaxQueryLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Query)] = [$"Query exceeds the {MaxQueryLength} character limit."]
            });
        }

        if (!RunbookSearchService.IsSupportedMode(request.Mode))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.Mode)] = ["Mode must be Hybrid, Semantic, or Keyword."]
            });
        }

        var response = await searchService.SearchAsync(request, cancellationToken);
        return TypedResults.Ok(response);
    }
}
