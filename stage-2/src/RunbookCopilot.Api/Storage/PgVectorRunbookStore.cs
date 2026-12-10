using System.Data;
using Npgsql;
using NpgsqlTypes;
using Pgvector;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Search;

namespace RunbookCopilot.Api.Storage;

/// <summary>
/// PostgreSQL + <c>pgvector</c> runbook store using HNSW cosine similarity,
/// GIN <c>tsvector</c> full-text search, parameterized metadata filters, and RRF fusion.
/// </summary>
public sealed class PgVectorRunbookStore : IRunbookStore, IAsyncDisposable, IDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly int _dimensions;
    private readonly SemaphoreSlim _schemaGate = new(1, 1);
    private volatile bool _schemaInitialized;

    public PgVectorRunbookStore(string connectionString, int dimensions)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("PostgreSQL connection string must not be empty.", nameof(connectionString));
        }

        if (dimensions < 16 || dimensions > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(dimensions), dimensions, "Embedding dimensions must be between 16 and 4096.");
        }

        _dimensions = dimensions;
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.UseVector();
        _dataSource = builder.Build();
    }

    public async Task<RunbookDocumentRecord?> GetDocumentBySourceAsync(string sourceFile, CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT document_id, source_file, content_hash, title, institution_type, channel, error_code, document_type, chunk_count, ingested_at_utc
            FROM runbook_documents
            WHERE LOWER(source_file) = LOWER(@source_file)
            LIMIT 1;
            """,
            conn);
        cmd.Parameters.Add(new NpgsqlParameter("@source_file", NpgsqlDbType.Text) { Value = sourceFile.Trim() });

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadDocument(reader) : null;
    }

    public async Task<IReadOnlyList<RunbookDocumentRecord>> ListDocumentsAsync(CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT document_id, source_file, content_hash, title, institution_type, channel, error_code, document_type, chunk_count, ingested_at_utc
            FROM runbook_documents
            ORDER BY source_file ASC;
            """,
            conn);

        var results = new List<RunbookDocumentRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(ReadDocument(reader));
        }

        return results;
    }

    public async Task<IReadOnlyList<RunbookChunkRecord>> GetChunksByDocumentAsync(string documentId, CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT chunk_id, document_id, source_file, chunk_index, title, section_title, content, institution_type, channel, error_code, document_type, embedding
            FROM runbook_chunks
            WHERE document_id = @document_id
            ORDER BY chunk_index ASC;
            """,
            conn);
        cmd.Parameters.Add(new NpgsqlParameter("@document_id", NpgsqlDbType.Text) { Value = documentId.Trim() });

        var chunks = new List<RunbookChunkRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            chunks.Add(ReadChunk(reader, readEmbedding: true));
        }

        return chunks;
    }

    public async Task UpsertDocumentAsync(
        RunbookDocumentRecord document,
        IReadOnlyList<RunbookChunkRecord> chunks,
        CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        await using (var upsertDoc = new NpgsqlCommand(
            """
            INSERT INTO runbook_documents (
                document_id, source_file, content_hash, title, institution_type, channel, error_code, document_type, chunk_count, ingested_at_utc
            )
            VALUES (
                @document_id, @source_file, @content_hash, @title, @institution_type, @channel, @error_code, @document_type, @chunk_count, @ingested_at_utc
            )
            ON CONFLICT (document_id) DO UPDATE SET
                source_file = EXCLUDED.source_file,
                content_hash = EXCLUDED.content_hash,
                title = EXCLUDED.title,
                institution_type = EXCLUDED.institution_type,
                channel = EXCLUDED.channel,
                error_code = EXCLUDED.error_code,
                document_type = EXCLUDED.document_type,
                chunk_count = EXCLUDED.chunk_count,
                ingested_at_utc = EXCLUDED.ingested_at_utc;
            """,
            conn,
            tx))
        {
            upsertDoc.Parameters.Add(new NpgsqlParameter("@document_id", NpgsqlDbType.Text) { Value = document.DocumentId });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@source_file", NpgsqlDbType.Text) { Value = document.SourceFile });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@content_hash", NpgsqlDbType.Text) { Value = document.ContentHash });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@title", NpgsqlDbType.Text) { Value = document.Metadata.Title });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@institution_type", NpgsqlDbType.Text) { Value = document.Metadata.InstitutionType });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@channel", NpgsqlDbType.Text) { Value = document.Metadata.Channel });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@error_code", NpgsqlDbType.Text) { Value = document.Metadata.ErrorCode });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@document_type", NpgsqlDbType.Text) { Value = document.Metadata.DocumentType });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@chunk_count", NpgsqlDbType.Integer) { Value = document.ChunkCount });
            upsertDoc.Parameters.Add(new NpgsqlParameter("@ingested_at_utc", NpgsqlDbType.TimestampTz) { Value = document.IngestedAtUtc });
            await upsertDoc.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var deleteOld = new NpgsqlCommand(
            "DELETE FROM runbook_chunks WHERE document_id = @document_id;",
            conn,
            tx))
        {
            deleteOld.Parameters.Add(new NpgsqlParameter("@document_id", NpgsqlDbType.Text) { Value = document.DocumentId });
            await deleteOld.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var chunk in chunks)
        {
            await using var insertChunk = new NpgsqlCommand(
                """
                INSERT INTO runbook_chunks (
                    chunk_id, document_id, source_file, chunk_index, title, section_title, content,
                    institution_type, channel, error_code, document_type, embedding
                )
                VALUES (
                    @chunk_id, @document_id, @source_file, @chunk_index, @title, @section_title, @content,
                    @institution_type, @channel, @error_code, @document_type, @embedding
                );
                """,
                conn,
                tx);

            insertChunk.Parameters.Add(new NpgsqlParameter("@chunk_id", NpgsqlDbType.Text) { Value = chunk.ChunkId });
            insertChunk.Parameters.Add(new NpgsqlParameter("@document_id", NpgsqlDbType.Text) { Value = chunk.DocumentId });
            insertChunk.Parameters.Add(new NpgsqlParameter("@source_file", NpgsqlDbType.Text) { Value = chunk.SourceFile });
            insertChunk.Parameters.Add(new NpgsqlParameter("@chunk_index", NpgsqlDbType.Integer) { Value = chunk.ChunkIndex });
            insertChunk.Parameters.Add(new NpgsqlParameter("@title", NpgsqlDbType.Text) { Value = chunk.Metadata.Title });
            insertChunk.Parameters.Add(new NpgsqlParameter("@section_title", NpgsqlDbType.Text) { Value = chunk.SectionTitle });
            insertChunk.Parameters.Add(new NpgsqlParameter("@content", NpgsqlDbType.Text) { Value = chunk.Content });
            insertChunk.Parameters.Add(new NpgsqlParameter("@institution_type", NpgsqlDbType.Text) { Value = chunk.Metadata.InstitutionType });
            insertChunk.Parameters.Add(new NpgsqlParameter("@channel", NpgsqlDbType.Text) { Value = chunk.Metadata.Channel });
            insertChunk.Parameters.Add(new NpgsqlParameter("@error_code", NpgsqlDbType.Text) { Value = chunk.Metadata.ErrorCode });
            insertChunk.Parameters.Add(new NpgsqlParameter("@document_type", NpgsqlDbType.Text) { Value = chunk.Metadata.DocumentType });
            insertChunk.Parameters.AddWithValue("@embedding", new Vector(chunk.Embedding));
            await insertChunk.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<(int DocumentCount, int ChunkCount)> GetStatsAsync(CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT
                (SELECT COUNT(*)::int FROM runbook_documents),
                (SELECT COUNT(*)::int FROM runbook_chunks);
            """,
            conn);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
        {
            return (reader.GetInt32(0), reader.GetInt32(1));
        }

        return (0, 0);
    }

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        string query,
        float[]? queryEmbedding,
        SearchFilter? filter,
        int topK,
        string mode,
        CancellationToken cancellationToken)
    {
        await EnsureSchemaAsync(cancellationToken);

        var candidateCount = Math.Max(topK * 4, 20);
        await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);

        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> semanticRanked =
            queryEmbedding is { Length: > 0 } && !string.Equals(mode, "Keyword", StringComparison.OrdinalIgnoreCase)
                ? await QuerySemanticAsync(conn, queryEmbedding, filter, candidateCount, cancellationToken)
                : [];

        IReadOnlyList<(RunbookChunkRecord Chunk, double Score)> keywordRanked =
            !string.Equals(mode, "Semantic", StringComparison.OrdinalIgnoreCase)
                ? await QueryKeywordAsync(conn, query, filter, candidateCount, cancellationToken)
                : [];

        if (string.Equals(mode, "Semantic", StringComparison.OrdinalIgnoreCase))
        {
            return semanticRanked
                .Take(topK)
                .Select((entry, idx) => HybridSearchMath.ToSearchHit(
                    entry.Chunk,
                    semanticScore: entry.Score,
                    keywordScore: null,
                    fusedScore: Math.Round(entry.Score, 6),
                    semanticRank: idx + 1,
                    keywordRank: null))
                .ToArray();
        }

        if (string.Equals(mode, "Keyword", StringComparison.OrdinalIgnoreCase))
        {
            return keywordRanked
                .Take(topK)
                .Select((entry, idx) => HybridSearchMath.ToSearchHit(
                    entry.Chunk,
                    semanticScore: null,
                    keywordScore: entry.Score,
                    fusedScore: Math.Round(entry.Score, 6),
                    semanticRank: null,
                    keywordRank: idx + 1))
                .ToArray();
        }

        return HybridSearchMath.FuseReciprocalRank(semanticRanked, keywordRanked, topK);
    }

    private static async Task<IReadOnlyList<(RunbookChunkRecord Chunk, double Score)>> QuerySemanticAsync(
        NpgsqlConnection conn,
        float[] queryEmbedding,
        SearchFilter? filter,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            """
            SELECT
                chunk_id, document_id, source_file, chunk_index, title, section_title, content,
                institution_type, channel, error_code, document_type,
                1.0 - (embedding <=> @query_vec) AS semantic_score
            FROM runbook_chunks
            WHERE (@channel IS NULL OR LOWER(channel) = LOWER(@channel))
              AND (@error_code IS NULL OR LOWER(error_code) = LOWER(@error_code))
              AND (@institution_type IS NULL OR LOWER(institution_type) = LOWER(@institution_type))
              AND (@document_type IS NULL OR LOWER(document_type) = LOWER(@document_type))
            ORDER BY embedding <=> @query_vec ASC
            LIMIT @limit;
            """,
            conn);

        cmd.Parameters.AddWithValue("@query_vec", new Vector(queryEmbedding));
        AddFilterParameters(cmd, filter);
        cmd.Parameters.Add(new NpgsqlParameter("@limit", NpgsqlDbType.Integer) { Value = limit });

        var list = new List<(RunbookChunkRecord, double)>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var chunk = ReadChunk(reader, readEmbedding: false);
            var score = reader.IsDBNull(11) ? 0.0 : reader.GetDouble(11);
            list.Add((chunk, score));
        }

        return list;
    }

    private static async Task<IReadOnlyList<(RunbookChunkRecord Chunk, double Score)>> QueryKeywordAsync(
        NpgsqlConnection conn,
        string query,
        SearchFilter? filter,
        int limit,
        CancellationToken cancellationToken)
    {
        var trimmed = query.Trim();
        var exactLike = $"%{trimmed}%";

        await using var cmd = new NpgsqlCommand(
            """
            SELECT
                chunk_id, document_id, source_file, chunk_index, title, section_title, content,
                institution_type, channel, error_code, document_type,
                (
                    ts_rank_cd(search_tsv, websearch_to_tsquery('english', @query))
                    + CASE
                        WHEN LOWER(error_code) = LOWER(@query_trim) THEN 1.5
                        WHEN error_code ILIKE @exact_like OR content ILIKE @exact_like THEN 0.5
                        ELSE 0.0
                      END
                )::double precision AS keyword_score
            FROM runbook_chunks
            WHERE (@channel IS NULL OR LOWER(channel) = LOWER(@channel))
              AND (@error_code IS NULL OR LOWER(error_code) = LOWER(@error_code))
              AND (@institution_type IS NULL OR LOWER(institution_type) = LOWER(@institution_type))
              AND (@document_type IS NULL OR LOWER(document_type) = LOWER(@document_type))
              AND (
                    search_tsv @@ websearch_to_tsquery('english', @query)
                    OR error_code ILIKE @exact_like
                    OR content ILIKE @exact_like
                  )
            ORDER BY keyword_score DESC
            LIMIT @limit;
            """,
            conn);

        cmd.Parameters.Add(new NpgsqlParameter("@query", NpgsqlDbType.Text) { Value = trimmed });
        cmd.Parameters.Add(new NpgsqlParameter("@query_trim", NpgsqlDbType.Text) { Value = trimmed });
        cmd.Parameters.Add(new NpgsqlParameter("@exact_like", NpgsqlDbType.Text) { Value = exactLike });
        AddFilterParameters(cmd, filter);
        cmd.Parameters.Add(new NpgsqlParameter("@limit", NpgsqlDbType.Integer) { Value = limit });

        var list = new List<(RunbookChunkRecord, double)>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var chunk = ReadChunk(reader, readEmbedding: false);
            var score = reader.IsDBNull(11) ? 0.0 : reader.GetDouble(11);
            list.Add((chunk, score));
        }

        return list;
    }

    private static void AddFilterParameters(NpgsqlCommand cmd, SearchFilter? filter)
    {
        cmd.Parameters.Add(new NpgsqlParameter("@channel", NpgsqlDbType.Text) { Value = ToDbFilterValue(filter?.Channel) });
        cmd.Parameters.Add(new NpgsqlParameter("@error_code", NpgsqlDbType.Text) { Value = ToDbFilterValue(filter?.ErrorCode) });
        cmd.Parameters.Add(new NpgsqlParameter("@institution_type", NpgsqlDbType.Text) { Value = ToDbFilterValue(filter?.InstitutionType) });
        cmd.Parameters.Add(new NpgsqlParameter("@document_type", NpgsqlDbType.Text) { Value = ToDbFilterValue(filter?.DocumentType) });
    }

    private static object ToDbFilterValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private async Task EnsureSchemaAsync(CancellationToken cancellationToken)
    {
        if (_schemaInitialized)
        {
            return;
        }

        await _schemaGate.WaitAsync(cancellationToken);
        try
        {
            if (_schemaInitialized)
            {
                return;
            }

            await using var conn = await _dataSource.OpenConnectionAsync(cancellationToken);

            await using (var extCmd = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector;", conn))
            {
                await extCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await conn.ReloadTypesAsync(cancellationToken);

            var ddl = $"""
                CREATE TABLE IF NOT EXISTS runbook_documents (
                    document_id TEXT PRIMARY KEY,
                    source_file TEXT UNIQUE NOT NULL,
                    content_hash TEXT NOT NULL,
                    title TEXT NOT NULL,
                    institution_type TEXT NOT NULL,
                    channel TEXT NOT NULL,
                    error_code TEXT NOT NULL,
                    document_type TEXT NOT NULL,
                    chunk_count INTEGER NOT NULL,
                    ingested_at_utc TIMESTAMPTZ NOT NULL
                );

                CREATE TABLE IF NOT EXISTS runbook_chunks (
                    chunk_id TEXT PRIMARY KEY,
                    document_id TEXT NOT NULL REFERENCES runbook_documents(document_id) ON DELETE CASCADE,
                    source_file TEXT NOT NULL,
                    chunk_index INTEGER NOT NULL,
                    title TEXT NOT NULL,
                    section_title TEXT NOT NULL,
                    content TEXT NOT NULL,
                    institution_type TEXT NOT NULL,
                    channel TEXT NOT NULL,
                    error_code TEXT NOT NULL,
                    document_type TEXT NOT NULL,
                    embedding vector({_dimensions}) NOT NULL,
                    search_tsv tsvector GENERATED ALWAYS AS (
                        to_tsvector(
                            'english',
                            coalesce(title, '') || ' ' ||
                            coalesce(section_title, '') || ' ' ||
                            coalesce(error_code, '') || ' ' ||
                            coalesce(content, '')
                        )
                    ) STORED
                );

                CREATE INDEX IF NOT EXISTS idx_runbook_chunks_embedding_hnsw
                    ON runbook_chunks USING hnsw (embedding vector_cosine_ops);

                CREATE INDEX IF NOT EXISTS idx_runbook_chunks_search_tsv
                    ON runbook_chunks USING gin (search_tsv);

                CREATE INDEX IF NOT EXISTS idx_runbook_chunks_metadata
                    ON runbook_chunks (channel, error_code, institution_type, document_type);
                """;

            await using var ddlCmd = new NpgsqlCommand(ddl, conn);
            await ddlCmd.ExecuteNonQueryAsync(cancellationToken);

            _schemaInitialized = true;
        }
        finally
        {
            _schemaGate.Release();
        }
    }

    private static RunbookDocumentRecord ReadDocument(NpgsqlDataReader reader)
    {
        var metadata = new RunbookMetadata(
            Title: reader.GetString(3),
            InstitutionType: reader.GetString(4),
            Channel: reader.GetString(5),
            ErrorCode: reader.GetString(6),
            DocumentType: reader.GetString(7));

        return new RunbookDocumentRecord(
            DocumentId: reader.GetString(0),
            SourceFile: reader.GetString(1),
            ContentHash: reader.GetString(2),
            Metadata: metadata,
            ChunkCount: reader.GetInt32(8),
            IngestedAtUtc: reader.GetFieldValue<DateTimeOffset>(9));
    }

    private static RunbookChunkRecord ReadChunk(NpgsqlDataReader reader, bool readEmbedding)
    {
        var metadata = new RunbookMetadata(
            Title: reader.GetString(4),
            InstitutionType: reader.GetString(7),
            Channel: reader.GetString(8),
            ErrorCode: reader.GetString(9),
            DocumentType: reader.GetString(10));

        var embedding = readEmbedding
            ? reader.GetFieldValue<Vector>(11).ToArray()
            : [];

        return new RunbookChunkRecord(
            ChunkId: reader.GetString(0),
            DocumentId: reader.GetString(1),
            SourceFile: reader.GetString(2),
            ChunkIndex: reader.GetInt32(3),
            SectionTitle: reader.GetString(5),
            Content: reader.GetString(6),
            Metadata: metadata,
            Embedding: embedding);
    }

    public void Dispose()
    {
        _dataSource.Dispose();
        _schemaGate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        await _dataSource.DisposeAsync();
        _schemaGate.Dispose();
    }
}
