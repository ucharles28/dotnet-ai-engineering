using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Storage;

/// <summary>
/// Persistence contract for ingested banking runbooks and their embedded chunks.
/// </summary>
public interface IRunbookStore
{
    Task<RunbookDocumentRecord?> GetDocumentBySourceAsync(string sourceFile, CancellationToken cancellationToken);
    Task<IReadOnlyList<RunbookDocumentRecord>> ListDocumentsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<RunbookChunkRecord>> GetChunksByDocumentAsync(string documentId, CancellationToken cancellationToken);
    Task UpsertDocumentAsync(
        RunbookDocumentRecord document,
        IReadOnlyList<RunbookChunkRecord> chunks,
        CancellationToken cancellationToken);
    Task<(int DocumentCount, int ChunkCount)> GetStatsAsync(CancellationToken cancellationToken);
}
