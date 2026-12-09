namespace RunbookCopilot.Api.Domain;

public sealed record RunbookMetadata(
    string Title,
    string InstitutionType,
    string Channel,
    string ErrorCode,
    string DocumentType);

public sealed record RunbookDocumentRecord(
    string DocumentId,
    string SourceFile,
    string ContentHash,
    RunbookMetadata Metadata,
    int ChunkCount,
    DateTimeOffset IngestedAtUtc);

public sealed record RunbookChunkRecord(
    string ChunkId,
    string DocumentId,
    string SourceFile,
    int ChunkIndex,
    string SectionTitle,
    string Content,
    RunbookMetadata Metadata,
    float[] Embedding);

public sealed record RunbookChunkPreview(
    string ChunkId,
    int ChunkIndex,
    string SectionTitle,
    string Content,
    int EmbeddingDimensions);

public sealed record IngestMarkdownRequest(
    string SourceFile,
    string MarkdownContent,
    RunbookMetadata? Metadata = null);

public sealed record IngestDocumentResult(
    string DocumentId,
    string SourceFile,
    string Status,
    int ChunkCount,
    int EmbeddingDimensions,
    string ContentHash);

public sealed record SeedIngestionSummary(
    int TotalFiles,
    int Ingested,
    int Updated,
    int Unchanged,
    int TotalChunks,
    IReadOnlyList<IngestDocumentResult> Results);
