namespace RunbookCopilot.Api.Domain;

public sealed record AskRunbookRequest(
    string Question,
    int TopK = 4,
    SearchFilter? Filter = null,
    string Mode = "Hybrid");

public sealed record CitationItem(
    int Index,
    string ChunkId,
    string DocumentId,
    string SourceFile,
    string Title,
    string SectionTitle,
    string Excerpt,
    RunbookMetadata Metadata,
    double FusedScore,
    double? SemanticScore,
    double? KeywordScore);

public sealed record CitationVerificationReport(
    bool IsGrounded,
    IReadOnlyList<int> ValidCitedIndices,
    IReadOnlyList<int> InvalidCitedIndices,
    IReadOnlyList<string> Warnings);

public sealed record AskMetadata(
    string Provider,
    string ModelId,
    string SearchMode,
    string StorageBackend,
    int RetrievedChunks,
    long RetrievalMs,
    long GenerationMs,
    long TotalMs,
    long? InputTokens,
    long? OutputTokens);

public sealed record AskRunbookResponse(
    string Question,
    string Answer,
    bool InsufficientEvidence,
    IReadOnlyList<CitationItem> Citations,
    CitationVerificationReport Verification,
    AskMetadata Metadata);

public sealed record AskStreamSourcesEvent(
    IReadOnlyList<CitationItem> Citations,
    long RetrievalMs);

public sealed record AskStreamTokenEvent(
    string Delta,
    int Sequence);

public sealed record AskStreamCompletedEvent(
    bool InsufficientEvidence,
    CitationVerificationReport Verification,
    AskMetadata Metadata);
