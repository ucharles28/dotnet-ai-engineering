using RunbookCopilot.Api.AI;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Search;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Tests;

public sealed class HybridSearchTests
{
    [Fact]
    public void FuseReciprocalRank_BoostsChunksPresentInBothSemanticAndKeywordLists()
    {
        var meta = new RunbookMetadata("Runbook", "CommercialBank", "POS-Acquiring", "DE39-91", "Postmortem");
        var chunkA = new RunbookChunkRecord("c1", "d1", "a.md", 0, "Hold Release", "Release HLD manually.", meta, []);
        var chunkB = new RunbookChunkRecord("c2", "d1", "b.md", 1, "Summary", "DE39=91 switch error.", meta, []);
        var chunkC = new RunbookChunkRecord("c3", "d1", "c.md", 2, "Other", "Unrelated note.", meta, []);

        var semantic = new List<(RunbookChunkRecord, double)> { (chunkA, 0.91), (chunkB, 0.85) };
        var keyword = new List<(RunbookChunkRecord, double)> { (chunkC, 2.0), (chunkB, 1.8) };

        var fused = HybridSearchMath.FuseReciprocalRank(semantic, keyword, topK: 3);

        Assert.Equal("c2", fused[0].ChunkId); // Appears #2 in both lists -> highest combined RRF
        Assert.Equal(2, fused[0].SemanticRank);
        Assert.Equal(2, fused[0].KeywordRank);
    }

    [Fact]
    public async Task InMemoryRunbookStore_AppliesMetadataFiltersAndRanksRelevantRunbookFirst()
    {
        var store = new InMemoryRunbookStore();
        var embedder = new MockEmbeddingGenerator("mock", 64);

        var posMeta = new RunbookMetadata("POS DE39=91 Postmortem", "CommercialBank", "POS-Acquiring", "DE39-91", "Postmortem");
        var nipMeta = new RunbookMetadata("NIP 504 Timeout", "CommercialBank", "NIP-Outward", "HTTP-504", "Runbook");

        var posText = "ISO-8583 DE39=91 switch inoperative left MemoHoldActive; run manual hold release SQL.";
        var nipText = "HTTP 504 timeout on NIP-Outward; run TSQ before reversing.";

        var vecs = await embedder.GenerateAsync([posText, nipText, "POS DE39=91 memo-hold release"]);

        await store.UpsertDocumentAsync(
            new RunbookDocumentRecord("doc-pos", "pos.md", "h1", posMeta, 1, DateTimeOffset.UtcNow),
            [new RunbookChunkRecord("doc-pos-c001", "doc-pos", "pos.md", 0, "Manual Hold Release", posText, posMeta, vecs[0].Vector.ToArray())],
            CancellationToken.None);

        await store.UpsertDocumentAsync(
            new RunbookDocumentRecord("doc-nip", "nip.md", "h2", nipMeta, 1, DateTimeOffset.UtcNow),
            [new RunbookChunkRecord("doc-nip-c001", "doc-nip", "nip.md", 0, "TSQ Procedure", nipText, nipMeta, vecs[1].Vector.ToArray())],
            CancellationToken.None);

        var unfiltered = await store.SearchAsync(
            "POS DE39=91 memo-hold release",
            vecs[2].Vector.ToArray(),
            filter: null,
            topK: 5,
            mode: "Hybrid",
            CancellationToken.None);

        Assert.Equal(2, unfiltered.Count);
        Assert.Equal("pos.md", unfiltered[0].SourceFile);

        var nipOnly = await store.SearchAsync(
            "POS DE39=91 memo-hold release",
            vecs[2].Vector.ToArray(),
            filter: new SearchFilter(Channel: "NIP-Outward"),
            topK: 5,
            mode: "Hybrid",
            CancellationToken.None);

        Assert.Single(nipOnly);
        Assert.Equal("nip.md", nipOnly[0].SourceFile);
    }
}
