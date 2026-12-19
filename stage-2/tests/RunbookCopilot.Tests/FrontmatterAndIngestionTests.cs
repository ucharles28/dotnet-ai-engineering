using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.AI;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Ingestion;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Tests;

public sealed class FrontmatterAndIngestionTests
{
    [Fact]
    public void FrontmatterParser_ExtractsMetadataAndFallsBackCleanly()
    {
        var markdown = """
            ---
            title: Custom NIP Timeout Guide
            institutionType: CommercialBank
            channel: NIP-Outward
            errorCode: HTTP-504
            documentType: Runbook
            ---

            ## Symptoms
            Timeout after 30s.
            """;

        var (meta, body) = FrontmatterParser.Parse(markdown, "nip-504.md");

        Assert.Equal("Custom NIP Timeout Guide", meta.Title);
        Assert.Equal("CommercialBank", meta.InstitutionType);
        Assert.Equal("NIP-Outward", meta.Channel);
        Assert.Equal("HTTP-504", meta.ErrorCode);
        Assert.Equal("Runbook", meta.DocumentType);
        Assert.StartsWith("## Symptoms", body);

        var (fallbackMeta, fallbackBody) = FrontmatterParser.Parse("## Plain Header\nBody text.", "plain-runbook_test.md");
        Assert.Equal("plain runbook test", fallbackMeta.Title);
        Assert.Equal("General", fallbackMeta.InstitutionType);
        Assert.Equal("All", fallbackMeta.Channel);
        Assert.Equal("NONE", fallbackMeta.ErrorCode);
        Assert.Equal("Runbook", fallbackMeta.DocumentType);
        Assert.Contains("Plain Header", fallbackBody);
    }

    [Fact]
    public async Task IngestMarkdownAsync_IsIdempotentOnUnchangedContent_AndUpdatesOnEdit()
    {
        var store = new InMemoryRunbookStore();
        var embedder = new MockEmbeddingGenerator("mock-embed", 64);
        var options = Options.Create(new CopilotOptions
        {
            Provider = "Mock",
            EmbeddingModelId = "mock-embed",
            EmbeddingDimensions = 64,
            MaxTokensPerChunk = 300,
            OverlapTokens = 40
        });
        var service = new RunbookIngestionService(embedder, store, options, NullLogger<RunbookIngestionService>.Instance);

        var v1 = """
            ---
            title: Test TSQ Playbook
            institutionType: CommercialBank
            channel: NIP-Outward
            errorCode: HTTP-504
            documentType: Runbook
            ---

            ## Guardrail
            Never reverse on HTTP 504 without running TSQ first.

            ## TSQ Query
            Call TransactionStatusQuery using the original SessionId.
            """;

        var first = await service.IngestMarkdownAsync("tsq-playbook.md", v1, null, CancellationToken.None);
        var second = await service.IngestMarkdownAsync("tsq-playbook.md", v1, null, CancellationToken.None);
        var third = await service.IngestMarkdownAsync("tsq-playbook.md", v1 + "\n\n## Escalation\nEscalate after 15 mins.", null, CancellationToken.None);

        Assert.Equal("Ingested", first.Status);
        Assert.True(first.ChunkCount >= 2);
        Assert.Equal(64, first.EmbeddingDimensions);

        Assert.Equal("Unchanged", second.Status);
        Assert.Equal(first.ContentHash, second.ContentHash);

        Assert.Equal("Updated", third.Status);
        Assert.NotEqual(first.ContentHash, third.ContentHash);

        var (docCount, chunkCount) = await store.GetStatsAsync(CancellationToken.None);
        Assert.Equal(1, docCount);
        Assert.Equal(third.ChunkCount, chunkCount);
    }
}
