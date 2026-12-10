using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Api.Search;

/// <summary>
/// Orchestrates Hybrid (Semantic Cosine + Full-Text Keyword RRF), Semantic-only,
/// and Keyword-only search with optional metadata filtering.
/// </summary>
public sealed class RunbookSearchService(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IRunbookStore store,
    IOptions<CopilotOptions> copilotOptions)
{
    private readonly CopilotOptions _options = copilotOptions.Value;

    public async Task<HybridSearchResponse> SearchAsync(
        HybridSearchRequest request,
        CancellationToken cancellationToken)
    {
        var normalizedMode = NormalizeMode(request.Mode);
        var clampedTopK = Math.Clamp(request.TopK, 1, 20);
        var stopwatch = Stopwatch.StartNew();

        float[]? queryEmbedding = null;
        if (!string.Equals(normalizedMode, "Keyword", StringComparison.OrdinalIgnoreCase))
        {
            var generated = await embeddingGenerator.GenerateAsync(
                [request.Query.Trim()],
                new EmbeddingGenerationOptions { Dimensions = _options.EmbeddingDimensions },
                cancellationToken);

            queryEmbedding = generated[0].Vector.ToArray();
        }

        var hits = await store.SearchAsync(
            request.Query.Trim(),
            queryEmbedding,
            request.Filter,
            clampedTopK,
            normalizedMode,
            cancellationToken);

        stopwatch.Stop();

        return new HybridSearchResponse(
            Query: request.Query.Trim(),
            Mode: normalizedMode,
            StorageBackend: _options.StorageBackend,
            Filter: request.Filter,
            TotalHits: hits.Count,
            ElapsedMs: stopwatch.ElapsedMilliseconds,
            Hits: hits);
    }

    public static string NormalizeMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "semantic" => "Semantic",
            "keyword" => "Keyword",
            _ => "Hybrid"
        };

    public static bool IsSupportedMode(string? mode) =>
        string.IsNullOrWhiteSpace(mode) ||
        mode.Trim().ToLowerInvariant() is "hybrid" or "semantic" or "keyword";
}
