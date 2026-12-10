using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Domain;

public sealed record SearchFilter(
    string? Channel = null,
    string? ErrorCode = null,
    string? InstitutionType = null,
    string? DocumentType = null);

public sealed record HybridSearchRequest(
    string Query,
    int TopK = 5,
    SearchFilter? Filter = null,
    string Mode = "Hybrid");

public sealed record SearchHit(
    string ChunkId,
    string DocumentId,
    string SourceFile,
    string Title,
    string SectionTitle,
    string Content,
    RunbookMetadata Metadata,
    double? SemanticScore,
    double? KeywordScore,
    double FusedScore,
    int? SemanticRank,
    int? KeywordRank);

public sealed record HybridSearchResponse(
    string Query,
    string Mode,
    string StorageBackend,
    SearchFilter? Filter,
    int TotalHits,
    long ElapsedMs,
    IReadOnlyList<SearchHit> Hits);
