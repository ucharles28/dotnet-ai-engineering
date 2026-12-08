using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace IncidentAnalyzer.Api.AI;

/// <summary>
/// Deterministic offline <see cref="IChatClient"/> for testing SSE streaming and DI wiring without an external LLM key.
/// </summary>
internal sealed class MockChatClient(string modelId) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Mock", new Uri("http://localhost/mock"), modelId);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var analysis = BuildSyntheticAnalysis(messages);
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, analysis))
        {
            ModelId = options?.ModelId ?? modelId,
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails
            {
                InputTokenCount = 128,
                OutputTokenCount = 96,
                TotalTokenCount = 224
            }
        };

        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var activeModel = options?.ModelId ?? modelId;
        var text = BuildSyntheticAnalysis(messages);

        const int chunkSize = 18;
        for (var i = 0; i < text.Length; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var slice = text.Substring(i, Math.Min(chunkSize, text.Length - i));
            yield return new ChatResponseUpdate(ChatRole.Assistant, slice)
            {
                ModelId = activeModel
            };

            await Task.Delay(20, cancellationToken);
        }

        yield return new ChatResponseUpdate(
            ChatRole.Assistant,
            [
                new UsageContent(new UsageDetails
                {
                    InputTokenCount = 128,
                    OutputTokenCount = 96,
                    TotalTokenCount = 224
                })
            ])
        {
            ModelId = activeModel,
            FinishReason = ChatFinishReason.Stop
        };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : _metadata.GetType() == serviceType ? _metadata : null;

    public void Dispose()
    {
    }

    private static string BuildSyntheticAnalysis(IEnumerable<ChatMessage> messages)
    {
        var lastUserMessage = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var logLower = lastUserMessage.ToLowerInvariant();

        if (logLower.Contains("idempotency"))
        {
            return """
                **Failure Classification:** Idempotency Conflict (Medium-High Severity)
                **Root Cause:** A retry storm reused an existing idempotency key with a differing request payload hash, causing the ledger gateway to reject the duplicate submission.
                **Customer & Ledger Impact:** Duplicate debit prevented; original transfer state should be verified before advising the caller.
                **Immediate Next Action:** Query the original transaction by correlation ID and return its authoritative settlement status rather than generating a new key.
                """;
        }

        if (logLower.Contains("91") || logLower.Contains("switch"))
        {
            return """
                **Failure Classification:** Upstream Card Switch Unavailable (ISO-8583 Code 91)
                **Root Cause:** The upstream issuer/switch did not respond within the authorization window, returning response code 91 (Issuer or Switch Inoperative).
                **Customer & Ledger Impact:** Authorization declined upstream; verify no local hold or memo-post remains unsettled.
                **Immediate Next Action:** Check switch heartbeat metrics and confirm automated reversal/expiry of any pending authorization hold.
                """;
        }

        return """
            **Failure Classification:** Upstream Settlement Timeout (High Severity)
            **Root Cause:** The outbound interbank transfer timed out waiting on the upstream settlement gateway after local ledger debit was recorded.
            **Customer & Ledger Impact:** Customer account reflects a pending debit with unconfirmed beneficiary credit (reconciliation risk).
            **Immediate Next Action:** Do not blindly retry; inspect transfer status on the settlement rail first and trigger an idempotent status-query or reversal workflow.
            """;
    }
}
