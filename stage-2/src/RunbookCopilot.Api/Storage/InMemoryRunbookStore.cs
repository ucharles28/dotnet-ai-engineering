using System.Collections.Concurrent;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Search;

namespace RunbookCopilot.Api.Storage;

/// <summary>
/// Thread-safe in-memory runbook store supporting filtered semantic, keyword, and hybrid RRF search.
/// </summary>
public sealed class InMemoryRunbookStore : IRunbookStore
{
    private readonly ConcurrentDictionary<string, RunbookDocumentRecord> _documentsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _docIdBySource = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IReadOnlyList<RunbookChunkRecord>> _chunksByDocId = new(StringComparer.OrdinalIgnoreCase);

    public Task<RunbookDocumentRecord?> GetDocumentBySourceAsync(string sourceFile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_docIdBySource.TryGetValue(sourceFile.Trim(), out var docId) &&
            _documentsById.TryGetValue(docId, out var document))
        {
            return Task.FromResult<RunbookDocumentRecord?>(document);
        }

        return Task.FromResult<RunbookDocumentRecord?>(null);
    }

    public Task<IReadOnlyList<RunbookDocumentRecord>> ListDocumentsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<RunbookDocumentRecord> list = _documentsById.Values
            .OrderBy(d => d.SourceFile, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<RunbookChunkRecord>> GetChunksByDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<RunbookChunkRecord> chunks = _chunksByDocId.TryGetValue(documentId.Trim(), out var found)
            ? found
            : [];

        return Task.FromResult(chunks);
    }

    public Task UpsertDocumentAsync(
        RunbookDocumentRecord document,
        IReadOnlyList<RunbookChunkRecord> chunks,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _docIdBySource[document.SourceFile] = document.DocumentId;
        _documentsById[document.DocumentId] = document;
        _chunksByDocId[document.DocumentId] = [.. chunks];

        return Task.CompletedTask;
    }

    public Task<(int DocumentCount, int ChunkCount)> GetStatsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var chunkCount = _chunksByDocId.Values.Sum(c => c.Count);
        return Task.FromResult((_documentsById.Count, chunkCount));
    }

    public Task<IReadOnlyList<SearchHit>> SearchAsync(
        string query,
        float[]? queryEmbedding,
        SearchFilter? filter,
        int topK,
        string mode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var filteredChunks = _chunksByDocId.Values
            .SelectMany(list => list)
            .Where(chunk => HybridSearchMath.MatchesFilter(chunk.Metadata, filter))
            .ToArray();

        if (filteredChunks.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<SearchHit>>([]);
        }

        var candidateCount = Math.Max(topK * 4, 20);

        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> semanticRanked =
            queryEmbedding is { Length: > 0 } && !string.Equals(mode, "Keyword", StringComparison.OrdinalIgnoreCase)
                ? filteredChunks
                    .Select(c => (Chunk: c, Score: HybridSearchMath.CosineSimilarity(queryEmbedding, c.Embedding)))
                    .OrderByDescending(x => x.Score)
                    .Take(candidateCount)
                    .ToArray()
                : [];

        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> keywordRanked =
            !string.Equals(mode, "Semantic", StringComparison.OrdinalIgnoreCase)
                ? filteredChunks
                    .Select(c => (Chunk: c, Score: HybridSearchMath.ComputeKeywordScore(query, c)))
                    .Where(x => x.Score > 0.0)
                    .OrderByDescending(x => x.Score)
                    .Take(candidateCount)
                    .ToArray()
                : [];

        if (string.Equals(mode, "Semantic", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<SearchHit> semanticHits = semanticRanked
                .Take(topK)
                .Select((entry, idx) => HybridSearchMath.ToSearchHit(
                    entry.Chunk,
                    semanticScore: entry.Score,
                    keywordScore: null,
                    fusedScore: Math.Round(entry.Score, 6),
                    semanticRank: idx + 1,
                    keywordRank: null))
                .ToArray();

            return Task.FromResult(semanticHits);
        }

        if (string.Equals(mode, "Keyword", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<SearchHit> keywordHits = keywordRanked
                .Take(topK)
                .Select((entry, idx) => HybridSearchMath.ToSearchHit(
                    entry.Chunk,
                    semanticScore: null,
                    keywordScore: entry.Score,
                    fusedScore: Math.Round(entry.Score, 6),
                    semanticRank: null,
                    keywordRank: idx + 1))
                .ToArray();

            return Task.FromResult(keywordHits);
        }

        return Task.FromResult(HybridSearchMath.FuseReciprocalRank(semanticRanked, keywordRanked, topK));
    }
}
