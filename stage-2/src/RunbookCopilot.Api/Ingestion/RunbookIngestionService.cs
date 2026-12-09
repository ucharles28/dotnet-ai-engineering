using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DataIngestion;
using Microsoft.Extensions.Options;
using Microsoft.ML.Tokenizers;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Api.Ingestion;

/// <summary>
/// Parses, chunks (via <see cref="MarkdownReader"/> + <see cref="HeaderChunker"/>), embeds,
/// and idempotently stores banking runbooks and postmortems.
/// </summary>
public sealed class RunbookIngestionService(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IRunbookStore store,
    IOptions<CopilotOptions> copilotOptions,
    ILogger<RunbookIngestionService> logger)
{
    private static readonly Tokenizer SharedTokenizer = TiktokenTokenizer.CreateForModel("gpt-4");
    private readonly CopilotOptions _options = copilotOptions.Value;

    public async Task<IngestDocumentResult> IngestMarkdownAsync(
        string sourceFile,
        string rawMarkdown,
        RunbookMetadata? metadataOverride,
        CancellationToken cancellationToken)
    {
        var normalizedSource = sourceFile.Trim();
        var (metadata, body) = FrontmatterParser.Parse(rawMarkdown, normalizedSource, metadataOverride);
        var canonicalContent = $"{metadata.Title}\n{metadata.InstitutionType}\n{metadata.Channel}\n{metadata.ErrorCode}\n{metadata.DocumentType}\n{body}";
        var contentHash = ComputeSha256Hex(canonicalContent);

        var existing = await store.GetDocumentBySourceAsync(normalizedSource, cancellationToken);
        if (existing is not null && string.Equals(existing.ContentHash, contentHash, StringComparison.Ordinal))
        {
            logger.LogInformation("Skipping unchanged runbook {SourceFile} (hash={Hash}).", normalizedSource, contentHash[..12]);
            return new IngestDocumentResult(
                DocumentId: existing.DocumentId,
                SourceFile: normalizedSource,
                Status: "Unchanged",
                ChunkCount: existing.ChunkCount,
                EmbeddingDimensions: _options.EmbeddingDimensions,
                ContentHash: contentHash);
        }

        var documentId = existing?.DocumentId ?? BuildDeterministicDocumentId(normalizedSource);
        var chunkRecords = await ChunkAndEmbedAsync(documentId, normalizedSource, body, metadata, cancellationToken);

        var docRecord = new RunbookDocumentRecord(
            DocumentId: documentId,
            SourceFile: normalizedSource,
            ContentHash: contentHash,
            Metadata: metadata,
            ChunkCount: chunkRecords.Count,
            IngestedAtUtc: DateTimeOffset.UtcNow);

        await store.UpsertDocumentAsync(docRecord, chunkRecords, cancellationToken);

        var status = existing is null ? "Ingested" : "Updated";
        logger.LogInformation(
            "{Status} runbook {SourceFile} into {ChunkCount} chunks ({Dimensions} dims).",
            status,
            normalizedSource,
            chunkRecords.Count,
            _options.EmbeddingDimensions);

        return new IngestDocumentResult(
            DocumentId: documentId,
            SourceFile: normalizedSource,
            Status: status,
            ChunkCount: chunkRecords.Count,
            EmbeddingDimensions: _options.EmbeddingDimensions,
            ContentHash: contentHash);
    }

    public async Task<SeedIngestionSummary> IngestSeedDirectoryAsync(
        string contentRootPath,
        CancellationToken cancellationToken)
    {
        var seedPath = Path.IsPathRooted(_options.SeedDirectory)
            ? _options.SeedDirectory
            : Path.GetFullPath(Path.Combine(contentRootPath, _options.SeedDirectory));

        if (!Directory.Exists(seedPath))
        {
            throw new DirectoryNotFoundException($"Seed runbook directory not found: '{seedPath}'.");
        }

        var markdownFiles = Directory
            .GetFiles(seedPath, "*.md", SearchOption.TopDirectoryOnly)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var results = new List<IngestDocumentResult>(markdownFiles.Length);
        foreach (var filePath in markdownFiles)
        {
            var content = await File.ReadAllTextAsync(filePath, cancellationToken);
            var fileName = Path.GetFileName(filePath);
            var result = await IngestMarkdownAsync(fileName, content, metadataOverride: null, cancellationToken);
            results.Add(result);
        }

        return new SeedIngestionSummary(
            TotalFiles: results.Count,
            Ingested: results.Count(r => r.Status == "Ingested"),
            Updated: results.Count(r => r.Status == "Updated"),
            Unchanged: results.Count(r => r.Status == "Unchanged"),
            TotalChunks: results.Sum(r => r.ChunkCount),
            Results: results);
    }

    private async Task<IReadOnlyList<RunbookChunkRecord>> ChunkAndEmbedAsync(
        string documentId,
        string sourceFile,
        string markdownBody,
        RunbookMetadata metadata,
        CancellationToken cancellationToken)
    {
        var reader = new MarkdownReader();
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(markdownBody));
        var ingestionDoc = await reader.ReadAsync(stream, sourceFile, "text/markdown", cancellationToken);

        var chunkerOptions = new IngestionChunkerOptions(SharedTokenizer)
        {
            MaxTokensPerChunk = Math.Max(64, _options.MaxTokensPerChunk),
            OverlapTokens = Math.Max(0, _options.OverlapTokens)
        };
        var chunker = new HeaderChunker(chunkerOptions);

        var rawChunks = new List<(string SectionTitle, string Content)>();
        await foreach (var chunk in chunker.ProcessAsync(ingestionDoc, cancellationToken))
        {
            var text = chunk.Content?.Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var sectionTitle = ExtractSectionTitle(chunk.Context, text, metadata.Title);
            rawChunks.Add((sectionTitle, text));
        }

        if (rawChunks.Count == 0 && !string.IsNullOrWhiteSpace(markdownBody))
        {
            rawChunks.Add((metadata.Title, markdownBody.Trim()));
        }

        var inputsToEmbed = rawChunks
            .Select(c => $"[{metadata.Channel} | {metadata.ErrorCode} | {metadata.Title} > {c.SectionTitle}]\n{c.Content}")
            .ToArray();

        var embeddingOptions = new EmbeddingGenerationOptions
        {
            Dimensions = _options.EmbeddingDimensions
        };

        var generated = await embeddingGenerator.GenerateAsync(inputsToEmbed, embeddingOptions, cancellationToken);
        if (generated.Count != rawChunks.Count)
        {
            throw new InvalidOperationException(
                $"Embedding generator returned {generated.Count} embeddings for {rawChunks.Count} chunks.");
        }

        var records = new List<RunbookChunkRecord>(rawChunks.Count);
        for (var i = 0; i < rawChunks.Count; i++)
        {
            records.Add(new RunbookChunkRecord(
                ChunkId: $"{documentId}-c{i + 1:D3}",
                DocumentId: documentId,
                SourceFile: sourceFile,
                ChunkIndex: i,
                SectionTitle: rawChunks[i].SectionTitle,
                Content: rawChunks[i].Content,
                Metadata: metadata,
                Embedding: generated[i].Vector.ToArray()));
        }

        return records;
    }

    private static string ExtractSectionTitle(string? context, string chunkContent, string fallbackTitle)
    {
        if (!string.IsNullOrWhiteSpace(context))
        {
            var cleaned = context.Trim().TrimStart('#').Trim();
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                return cleaned;
            }
        }

        foreach (var line in chunkContent.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#'))
            {
                var heading = trimmed.TrimStart('#').Trim();
                if (!string.IsNullOrWhiteSpace(heading))
                {
                    return heading;
                }
            }
        }

        return fallbackTitle;
    }

    private static string BuildDeterministicDocumentId(string sourceFile)
    {
        var hash = ComputeSha256Hex(sourceFile.ToLowerInvariant());
        return $"doc-{hash[..12]}";
    }

    private static string ComputeSha256Hex(string input) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
}
