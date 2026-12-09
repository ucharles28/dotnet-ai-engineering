using System.Collections.Concurrent;
using RunbookCopilot.Api.Domain;

namespace RunbookCopilot.Api.Storage;

/// <summary>
/// Thread-safe in-memory runbook store used during Milestone 1 and offline testing.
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
}
