using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Ingestion;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Api.Endpoints;

/// <summary>
/// Minimal API route registrations for health, runbook ingestion, and document inspection.
/// </summary>
public static class DocumentEndpoints
{
    private const int MaxMarkdownLength = 200_000;
    private const long MaxPdfBytes = 10 * 1024 * 1024;

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", async (
            IOptions<CopilotOptions> options,
            IRunbookStore store,
            CancellationToken cancellationToken) =>
        {
            var ai = options.Value;
            var (documentCount, chunkCount) = await store.GetStatsAsync(cancellationToken);

            return TypedResults.Ok(new
            {
                status = "healthy",
                provider = ai.Provider,
                chatModelId = ai.ChatModelId,
                fallbackChatModelId = ai.FallbackChatModelId,
                embeddingModelId = ai.EmbeddingModelId,
                embeddingDimensions = ai.EmbeddingDimensions,
                storageBackend = ai.StorageBackend,
                documentCount,
                chunkCount,
                timestampUtc = DateTimeOffset.UtcNow
            });
        })
        .WithName("CopilotHealthCheck");

        var docs = app.MapGroup("/api/documents");

        docs.MapPost("/ingest", IngestMarkdownAsync)
            .WithName("IngestMarkdownRunbook");

        docs.MapPost("/ingest-pdf", IngestPdfAsync)
            .DisableAntiforgery()
            .WithName("IngestPdfRunbook");

        docs.MapPost("/ingest-seed", IngestSeedAsync)
            .WithName("IngestSeedRunbooks");

        docs.MapGet("", ListDocumentsAsync)
            .WithName("ListRunbookDocuments");

        docs.MapGet("/{documentId}/chunks", GetDocumentChunksAsync)
            .WithName("GetRunbookDocumentChunks");

        return app;
    }

    private static async Task<IResult> IngestMarkdownAsync(
        IngestMarkdownRequest request,
        RunbookIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SourceFile))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.SourceFile)] = ["SourceFile must not be empty."]
            });
        }

        if (string.IsNullOrWhiteSpace(request.MarkdownContent))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.MarkdownContent)] = ["MarkdownContent must not be empty."]
            });
        }

        if (request.MarkdownContent.Length > MaxMarkdownLength)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(request.MarkdownContent)] = [$"MarkdownContent exceeds {MaxMarkdownLength} characters."]
            });
        }

        var result = await ingestionService.IngestMarkdownAsync(
            request.SourceFile,
            request.MarkdownContent,
            request.Metadata,
            cancellationToken);

        return TypedResults.Ok(result);
    }

    private static async Task<IResult> IngestPdfAsync(
        IFormFile file,
        [FromForm] string? title,
        [FromForm] string? institutionType,
        [FromForm] string? channel,
        [FromForm] string? errorCode,
        [FromForm] string? documentType,
        PdfTextExtractor pdfExtractor,
        RunbookIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(file)] = ["A non-empty PDF file is required."]
            });
        }

        if (file.Length > MaxPdfBytes)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(file)] = ["PDF file exceeds the 10 MB upload limit."]
            });
        }

        if (!file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(file)] = ["Only .pdf files are supported on this endpoint."]
            });
        }

        var safeFileName = Path.GetFileName(file.FileName);
        var resolvedTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(safeFileName)
            : title.Trim();

        string markdown;
        await using (var stream = file.OpenReadStream())
        {
            markdown = pdfExtractor.ExtractAsMarkdown(stream, resolvedTitle);
        }

        if (string.IsNullOrWhiteSpace(markdown))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                [nameof(file)] = ["No extractable text was found in the PDF."]
            });
        }

        var metadataOverride = new RunbookMetadata(
            Title: resolvedTitle,
            InstitutionType: string.IsNullOrWhiteSpace(institutionType) ? "General" : institutionType.Trim(),
            Channel: string.IsNullOrWhiteSpace(channel) ? "All" : channel.Trim(),
            ErrorCode: string.IsNullOrWhiteSpace(errorCode) ? "NONE" : errorCode.Trim(),
            DocumentType: string.IsNullOrWhiteSpace(documentType) ? "Runbook" : documentType.Trim());

        var result = await ingestionService.IngestMarkdownAsync(
            safeFileName,
            markdown,
            metadataOverride,
            cancellationToken);

        return TypedResults.Ok(result);
    }

    private static async Task<IResult> IngestSeedAsync(
        RunbookIngestionService ingestionService,
        IHostEnvironment environment,
        CancellationToken cancellationToken)
    {
        var summary = await ingestionService.IngestSeedDirectoryAsync(
            environment.ContentRootPath,
            cancellationToken);

        return TypedResults.Ok(summary);
    }

    private static async Task<IResult> ListDocumentsAsync(
        IRunbookStore store,
        CancellationToken cancellationToken)
    {
        var docs = await store.ListDocumentsAsync(cancellationToken);
        return TypedResults.Ok(docs);
    }

    private static async Task<IResult> GetDocumentChunksAsync(
        string documentId,
        IRunbookStore store,
        CancellationToken cancellationToken)
    {
        var chunks = await store.GetChunksByDocumentAsync(documentId, cancellationToken);
        if (chunks.Count == 0)
        {
            return TypedResults.NotFound(new { message = $"No chunks found for document '{documentId}'." });
        }

        var previews = chunks
            .Select(c => new RunbookChunkPreview(
                c.ChunkId,
                c.ChunkIndex,
                c.SectionTitle,
                c.Content,
                c.Embedding.Length))
            .ToArray();

        return TypedResults.Ok(previews);
    }
}
