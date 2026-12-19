using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.AI;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Rag;
using RunbookCopilot.Api.Search;
using RunbookCopilot.Api.Storage;
using RunbookCopilot.Tests.Fakes;

namespace RunbookCopilot.Tests;

public sealed class RunbookQaServiceTests
{
    [Fact]
    public async Task AskAsync_ReturnsGroundedAnswerWithVerifiedCitations()
    {
        var (qaService, fakeChat) = await CreateSeededQaServiceAsync();
        fakeChat.EnqueueResponse("Confirm DE39=91 and zero clearing rows before releasing the memo-hold [1].");

        var response = await qaService.AskAsync(
            new AskRunbookRequest("How do I release a POS DE39=91 memo-hold?", TopK: 2, Mode: "Hybrid"),
            CancellationToken.None);

        Assert.False(response.InsufficientEvidence);
        Assert.True(response.Verification.IsGrounded);
        Assert.Equal([1], response.Verification.ValidCitedIndices);
        Assert.Single(response.Citations);
        Assert.Equal(1, fakeChat.CallCount);
        Assert.Equal(210, response.Metadata.InputTokens);
        Assert.Equal(65, response.Metadata.OutputTokens);
    }

    [Fact]
    public async Task AskAsync_ShortCircuitsWithoutCallingLlm_WhenZeroSourcesMatchFilter()
    {
        var (qaService, fakeChat) = await CreateSeededQaServiceAsync();

        var response = await qaService.AskAsync(
            new AskRunbookRequest(
                "How do I release a hold?",
                TopK: 3,
                Filter: new SearchFilter(Channel: "NonExistentRail"),
                Mode: "Hybrid"),
            CancellationToken.None);

        Assert.True(response.InsufficientEvidence);
        Assert.Empty(response.Citations);
        Assert.Equal(0, fakeChat.CallCount);
        Assert.Contains(CitationVerifier.InsufficientEvidenceMarker, response.Answer);
    }

    [Fact]
    public async Task AskStreamAsync_YieldsSourcesTokensAndCompletedEvents()
    {
        var (qaService, fakeChat) = await CreateSeededQaServiceAsync();
        fakeChat.EnqueueStreamTokens("Check ", "DE39=91 ", "first [1].");

        var events = new List<(string? EventType, object? Data)>();
        await foreach (var item in qaService.AskStreamAsync(
            new AskRunbookRequest("How do I handle DE39=91?", TopK: 2, Mode: "Hybrid"),
            CancellationToken.None))
        {
            events.Add((item.EventType, item.Data));
        }

        Assert.Equal("sources", events[0].EventType);
        Assert.Equal("completed", events[^1].EventType);
        Assert.Equal(3, events.Count(e => e.EventType == "token"));

        var completed = Assert.IsType<AskStreamCompletedEvent>(events[^1].Data);
        Assert.False(completed.InsufficientEvidence);
        Assert.True(completed.Verification.IsGrounded);
        Assert.Equal([1], completed.Verification.ValidCitedIndices);
        Assert.Equal(210, completed.Metadata.InputTokens);
    }

    private static async Task<(RunbookQaService QaService, FakeChatClient FakeChat)> CreateSeededQaServiceAsync()
    {
        var store = new InMemoryRunbookStore();
        var embedder = new MockEmbeddingGenerator("mock-embed", 64);
        var fakeChat = new FakeChatClient();
        var options = Options.Create(new CopilotOptions
        {
            Provider = "Fake",
            ChatModelId = "gemini-3.6-flash",
            EmbeddingModelId = "mock-embed",
            EmbeddingDimensions = 64
        });

        var meta = new RunbookMetadata("POS DE39=91 Postmortem", "CommercialBank", "POS-Acquiring", "DE39-91", "Postmortem");
        var text = "Confirm DE39=91 and zero clearing rows exist before releasing MemoHoldActive.";
        var vec = (await embedder.GenerateAsync([text]))[0].Vector.ToArray();

        await store.UpsertDocumentAsync(
            new RunbookDocumentRecord("doc-pos", "pos-de39-91.md", "hash-1", meta, 1, DateTimeOffset.UtcNow),
            [new RunbookChunkRecord("doc-pos-c001", "doc-pos", "pos-de39-91.md", 0, "Manual Hold Release", text, meta, vec)],
            CancellationToken.None);

        var searchService = new RunbookSearchService(embedder, store, options);
        var qaService = new RunbookQaService(searchService, fakeChat, options, NullLogger<RunbookQaService>.Instance);
        return (qaService, fakeChat);
    }
}
