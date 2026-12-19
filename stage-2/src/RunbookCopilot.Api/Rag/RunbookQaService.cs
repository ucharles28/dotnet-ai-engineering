using System.Diagnostics;
using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Domain;
using RunbookCopilot.Api.Search;

namespace RunbookCopilot.Api.Rag;

/// <summary>
/// Orchestrates hybrid retrieval, strictly grounded LLM generation (buffered and SSE streamed),
/// and deterministic citation verification.
/// </summary>
public sealed partial class RunbookQaService(
    RunbookSearchService searchService,
    IChatClient chatClient,
    IOptions<CopilotOptions> copilotOptions,
    ILogger<RunbookQaService> logger)
{
    private const int MaxExcerptLength = 320;
    private readonly CopilotOptions _options = copilotOptions.Value;

    public async Task<AskRunbookResponse> AskAsync(
        AskRunbookRequest request,
        CancellationToken cancellationToken)
    {
        var totalStopwatch = Stopwatch.StartNew();
        var (searchResponse, citations, sourcePairs) = await RetrieveSourcesAsync(request, cancellationToken);

        if (citations.Count == 0)
        {
            totalStopwatch.Stop();
            var refusal = BuildZeroHitRefusal(request);
            var (_, emptyReport) = CitationVerifier.Verify(refusal, 0);

            return new AskRunbookResponse(
                Question: request.Question.Trim(),
                Answer: refusal,
                InsufficientEvidence: true,
                Citations: [],
                Verification: emptyReport,
                Metadata: new AskMetadata(
                    Provider: _options.Provider,
                    ModelId: _options.ChatModelId,
                    SearchMode: searchResponse.Mode,
                    StorageBackend: searchResponse.StorageBackend,
                    RetrievedChunks: 0,
                    RetrievalMs: searchResponse.ElapsedMs,
                    GenerationMs: 0,
                    TotalMs: totalStopwatch.ElapsedMilliseconds,
                    InputTokens: 0,
                    OutputTokens: 0));
        }

        var messages = RagPrompts.BuildGroundedQaMessages(request.Question, sourcePairs);
        var genStopwatch = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(messages, _options.ToChatOptions(), cancellationToken);
        genStopwatch.Stop();
        totalStopwatch.Stop();

        var answer = response.Text?.Trim() ?? string.Empty;
        var (insufficient, verification) = CitationVerifier.Verify(answer, citations.Count);

        if (!verification.IsGrounded)
        {
            logger.LogWarning(
                "Citation verification flagged potential ungrounded response: {Warnings}",
                string.Join("; ", verification.Warnings));
        }

        return new AskRunbookResponse(
            Question: request.Question.Trim(),
            Answer: answer,
            InsufficientEvidence: insufficient,
            Citations: citations,
            Verification: verification,
            Metadata: new AskMetadata(
                Provider: _options.Provider,
                ModelId: string.IsNullOrWhiteSpace(response.ModelId) ? _options.ChatModelId : response.ModelId,
                SearchMode: searchResponse.Mode,
                StorageBackend: searchResponse.StorageBackend,
                RetrievedChunks: citations.Count,
                RetrievalMs: searchResponse.ElapsedMs,
                GenerationMs: genStopwatch.ElapsedMilliseconds,
                TotalMs: totalStopwatch.ElapsedMilliseconds,
                InputTokens: response.Usage?.InputTokenCount,
                OutputTokens: response.Usage?.OutputTokenCount));
    }

    public async IAsyncEnumerable<SseItem<object>> AskStreamAsync(
        AskRunbookRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var totalStopwatch = Stopwatch.StartNew();
        var (searchResponse, citations, sourcePairs) = await RetrieveSourcesAsync(request, cancellationToken);

        yield return new SseItem<object>(
            new AskStreamSourcesEvent(citations, searchResponse.ElapsedMs),
            eventType: "sources")
        {
            EventId = "1"
        };

        if (citations.Count == 0)
        {
            var refusal = BuildZeroHitRefusal(request);
            var (_, emptyReport) = CitationVerifier.Verify(refusal, 0);

            yield return new SseItem<object>(
                new AskStreamTokenEvent(refusal, 1),
                eventType: "token")
            {
                EventId = "2"
            };

            totalStopwatch.Stop();
            yield return new SseItem<object>(
                new AskStreamCompletedEvent(
                    InsufficientEvidence: true,
                    Verification: emptyReport,
                    Metadata: new AskMetadata(
                        Provider: _options.Provider,
                        ModelId: _options.ChatModelId,
                        SearchMode: searchResponse.Mode,
                        StorageBackend: searchResponse.StorageBackend,
                        RetrievedChunks: 0,
                        RetrievalMs: searchResponse.ElapsedMs,
                        GenerationMs: 0,
                        TotalMs: totalStopwatch.ElapsedMilliseconds,
                        InputTokens: 0,
                        OutputTokens: 0)),
                eventType: "completed")
            {
                EventId = "3"
            };

            yield break;
        }

        var messages = RagPrompts.BuildGroundedQaMessages(request.Question, sourcePairs);
        var chatOptions = _options.ToChatOptions();
        var genStopwatch = Stopwatch.StartNew();

        var sequence = 0;
        long? inputTokens = null;
        long? outputTokens = null;
        var activeModel = _options.ChatModelId;
        var fullAnswer = new StringBuilder();

        await using var enumerator = chatClient
            .GetStreamingResponseAsync(messages, chatOptions, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    break;
                }

                update = enumerator.Current;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                logger.LogInformation("SSE RAG stream cancelled by client after {ElapsedMs} ms.", totalStopwatch.ElapsedMilliseconds);
                yield break;
            }

            if (!string.IsNullOrWhiteSpace(update.ModelId))
            {
                activeModel = update.ModelId;
            }

            var usage = update.Contents.OfType<UsageContent>().LastOrDefault()?.Details;
            if (usage is not null)
            {
                inputTokens = usage.InputTokenCount ?? inputTokens;
                outputTokens = usage.OutputTokenCount ?? outputTokens;
            }

            if (!string.IsNullOrEmpty(update.Text))
            {
                sequence++;
                fullAnswer.Append(update.Text);
                yield return new SseItem<object>(
                    new AskStreamTokenEvent(update.Text, sequence),
                    eventType: "token")
                {
                    EventId = (sequence + 1).ToString()
                };
            }
        }

        genStopwatch.Stop();
        totalStopwatch.Stop();

        var (insufficient, verification) = CitationVerifier.Verify(fullAnswer.ToString(), citations.Count);

        yield return new SseItem<object>(
            new AskStreamCompletedEvent(
                InsufficientEvidence: insufficient,
                Verification: verification,
                Metadata: new AskMetadata(
                    Provider: _options.Provider,
                    ModelId: activeModel,
                    SearchMode: searchResponse.Mode,
                    StorageBackend: searchResponse.StorageBackend,
                    RetrievedChunks: citations.Count,
                    RetrievalMs: searchResponse.ElapsedMs,
                    GenerationMs: genStopwatch.ElapsedMilliseconds,
                    TotalMs: totalStopwatch.ElapsedMilliseconds,
                    InputTokens: inputTokens,
                    OutputTokens: outputTokens)),
            eventType: "completed")
        {
            EventId = (sequence + 2).ToString()
        };
    }

    private async Task<(
        HybridSearchResponse SearchResponse,
        IReadOnlyList<CitationItem> Citations,
        IReadOnlyList<(CitationItem Citation, string FullContent)> SourcePairs)> RetrieveSourcesAsync(
        AskRunbookRequest request,
        CancellationToken cancellationToken)
    {
        var searchRequest = new HybridSearchRequest(
            Query: request.Question,
            TopK: Math.Clamp(request.TopK, 1, 10),
            Filter: request.Filter,
            Mode: request.Mode);

        var searchResponse = await searchService.SearchAsync(searchRequest, cancellationToken);

        var citations = new List<CitationItem>(searchResponse.Hits.Count);
        var sourcePairs = new List<(CitationItem Citation, string FullContent)>(searchResponse.Hits.Count);

        for (var i = 0; i < searchResponse.Hits.Count; i++)
        {
            var hit = searchResponse.Hits[i];
            var citation = new CitationItem(
                Index: i + 1,
                ChunkId: hit.ChunkId,
                DocumentId: hit.DocumentId,
                SourceFile: hit.SourceFile,
                Title: hit.Title,
                SectionTitle: hit.SectionTitle,
                Excerpt: BuildExcerpt(hit.Content),
                Metadata: hit.Metadata,
                FusedScore: hit.FusedScore,
                SemanticScore: hit.SemanticScore,
                KeywordScore: hit.KeywordScore);

            citations.Add(citation);
            sourcePairs.Add((citation, hit.Content));
        }

        return (searchResponse, citations, sourcePairs);
    }

    private static string BuildExcerpt(string content)
    {
        var collapsed = WhitespaceRegex().Replace(content, " ").Trim();
        return collapsed.Length <= MaxExcerptLength
            ? collapsed
            : $"{collapsed[..MaxExcerptLength].TrimEnd()}...";
    }

    private static string BuildZeroHitRefusal(AskRunbookRequest request)
    {
        var filterNote = request.Filter is null
            ? string.Empty
            : " matching the supplied metadata filters";

        return $"{CitationVerifier.InsufficientEvidenceMarker}: No indexed runbook or postmortem sections{filterNote} matched your question. Try broadening filters or ingesting the relevant operational runbook.";
    }

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
