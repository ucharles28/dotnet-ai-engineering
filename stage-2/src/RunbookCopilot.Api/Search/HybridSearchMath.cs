using System.Numerics.Tensors;
using System.Text.RegularExpressions;
using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Search;

/// <summary>
/// Deterministic cosine similarity, keyword scoring, metadata filtering, and Reciprocal Rank Fusion (RRF) helpers.
/// </summary>
public static partial class HybridSearchMath
{
    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.IsEmpty || b.IsEmpty || a.Length != b.Length)
        {
            return 0.0;
        }

        var similarity = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsNaN(similarity) ? 0.0 : similarity;
    }

    public static bool MatchesFilter(RunbookMetadata metadata, SearchFilter? filter)
    {
        if (filter is null)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(filter.Channel) &&
            !string.Equals(metadata.Channel, filter.Channel.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filter.ErrorCode) &&
            !string.Equals(metadata.ErrorCode, filter.ErrorCode.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filter.InstitutionType) &&
            !string.Equals(metadata.InstitutionType, filter.InstitutionType.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(filter.DocumentType) &&
            !string.Equals(metadata.DocumentType, filter.DocumentType.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static double ComputeKeywordScore(string query, RunbookChunkRecord chunk)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return 0.0;
        }

        var trimmedQuery = query.Trim();
        var queryLower = trimmedQuery.ToLowerInvariant();
        var contentLower = chunk.Content.ToLowerInvariant();
        var sectionLower = chunk.SectionTitle.ToLowerInvariant();
        var titleLower = chunk.Metadata.Title.ToLowerInvariant();
        var errorCodeLower = chunk.Metadata.ErrorCode.ToLowerInvariant();

        double score = 0.0;

        // Exact error code or phrase boost (high precision for fintech codes like DE39=91, HTTP-504, ERR_*)
        if (!string.IsNullOrWhiteSpace(errorCodeLower) &&
            errorCodeLower != "none" &&
            (queryLower.Contains(errorCodeLower, StringComparison.Ordinal) ||
             errorCodeLower.Contains(queryLower, StringComparison.Ordinal)))
        {
            score += 2.5;
        }

        if (contentLower.Contains(queryLower, StringComparison.Ordinal) ||
            sectionLower.Contains(queryLower, StringComparison.Ordinal))
        {
            score += 1.5;
        }

        var queryTerms = TokenRegex()
            .Matches(queryLower)
            .Select(m => m.Value)
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (queryTerms.Length == 0)
        {
            return score;
        }

        var matchedTerms = 0;
        foreach (var term in queryTerms)
        {
            var termHits = 0;
            if (errorCodeLower.Contains(term, StringComparison.Ordinal))
            {
                termHits += 3;
            }

            if (sectionLower.Contains(term, StringComparison.Ordinal) ||
                titleLower.Contains(term, StringComparison.Ordinal))
            {
                termHits += 2;
            }

            if (contentLower.Contains(term, StringComparison.Ordinal))
            {
                termHits += 1;
            }

            if (termHits > 0)
            {
                matchedTerms++;
                score += termHits * 0.35;
            }
        }

        var coverage = (double)matchedTerms / queryTerms.Length;
        return score * (0.5 + 0.5 * coverage);
    }

    public static IReadOnlyList<SearchHit> FuseReciprocalRank(
        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> semanticRanked,
        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> keywordRanked,
        int topK,
        int rrfK = 60)
    {
        var byChunkId = new Dictionary<string, (RunbookChunkRecord Chunk, double? SemScore, double? KwScore, int? SemRank, int? KwRank, double RrfScore)>(
            StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < semanticRanked.Count; i++)
        {
            var (chunk, score) = semanticRanked[i];
            var rank = i + 1;
            var rrf = 1.0 / (rrfK + rank);

            byChunkId[chunk.ChunkId] = (chunk, score, null, rank, null, rrf);
        }

        for (var i = 0; i < keywordRanked.Count; i++)
        {
            var (chunk, score) = keywordRanked[i];
            var rank = i + 1;
            var rrf = 1.0 / (rrfK + rank);

            if (byChunkId.TryGetValue(chunk.ChunkId, out var existing))
            {
                byChunkId[chunk.ChunkId] = (
                    existing.Chunk,
                    existing.SemScore,
                    score,
                    existing.SemRank,
                    rank,
                    existing.RrfScore + rrf);
            }
            else
            {
                byChunkId[chunk.ChunkId] = (chunk, null, score, null, rank, rrf);
            }
        }

        return byChunkId.Values
            .OrderByDescending(entry => entry.RrfScore)
            .ThenByDescending(entry => entry.KwScore ?? 0.0)
            .ThenByDescending(entry => entry.SemScore ?? 0.0)
            .Take(topK)
            .Select(entry => ToSearchHit(
                entry.Chunk,
                entry.SemScore,
                entry.KwScore,
                Math.Round(entry.RrfScore, 6),
                entry.SemRank,
                entry.KwRank))
            .ToArray();
    }

    public static SearchHit ToSearchHit(
        RunbookChunkRecord chunk,
        double? semanticScore,
        double? keywordScore,
        double fusedScore,
        int? semanticRank,
        int? keywordRank) =>
        new(
            ChunkId: chunk.ChunkId,
            DocumentId: chunk.DocumentId,
            SourceFile: chunk.SourceFile,
            Title: chunk.Metadata.Title,
            SectionTitle: chunk.SectionTitle,
            Content: chunk.Content,
            Metadata: chunk.Metadata,
            SemanticScore: semanticScore.HasValue ? Math.Round(semanticScore.Value, 6) : null,
            KeywordScore: keywordScore.HasValue ? Math.Round(keywordScore.Value, 6) : null,
            FusedScore: fusedScore,
            SemanticRank: semanticRank,
            KeywordRank: keywordRank);

    [GeneratedRegex(@"[a-z0-9_=-]+", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();
}
