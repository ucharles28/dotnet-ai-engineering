using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace RunbookCopilot.Tests.Fakes;

public sealed class FakeChatClient : IChatClient
{
    private readonly Queue<Func<IList<ChatMessage>, ChatOptions?, ChatResponse>> _responseHandlers = new();
    private readonly Queue<Func<IList<ChatMessage>, ChatOptions?, IAsyncEnumerable<ChatResponseUpdate>>> _streamHandlers = new();

    public List<(IList<ChatMessage> Messages, ChatOptions? Options)> Invocations { get; } = [];
    public int CallCount => Invocations.Count;

    public void EnqueueResponse(string text, string? modelId = "fake-rag-model", long inputTokens = 210, long outputTokens = 65)
    {
        _responseHandlers.Enqueue((_, options) => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = options?.ModelId ?? modelId,
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails
            {
                InputTokenCount = inputTokens,
                OutputTokenCount = outputTokens,
                TotalTokenCount = inputTokens + outputTokens
            }
        });
    }

    public void EnqueueStreamTokens(params string[] tokens)
    {
        _streamHandlers.Enqueue((_, options) => YieldTokens(tokens, options?.ModelId ?? "fake-rag-model"));
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var list = messages as IList<ChatMessage> ?? [.. messages];
        Invocations.Add((list, options));

        if (_responseHandlers.Count == 0)
        {
            throw new InvalidOperationException("FakeChatClient has no queued response handlers.");
        }

        return Task.FromResult(_responseHandlers.Dequeue()(list, options));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var list = messages as IList<ChatMessage> ?? [.. messages];
        Invocations.Add((list, options));

        if (_streamHandlers.Count == 0)
        {
            throw new InvalidOperationException("FakeChatClient has no queued stream handlers.");
        }

        return _streamHandlers.Dequeue()(list, options);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> YieldTokens(
        IEnumerable<string> tokens,
        string modelId,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var token in tokens)
        {
            ct.ThrowIfCancellationRequested();
            yield return new ChatResponseUpdate(ChatRole.Assistant, token) { ModelId = modelId };
            await Task.Yield();
        }

        yield return new ChatResponseUpdate(
            ChatRole.Assistant,
            [
                new UsageContent(new UsageDetails
                {
                    InputTokenCount = 210,
                    OutputTokenCount = 65,
                    TotalTokenCount = 275
                })
            ])
        {
            ModelId = modelId,
            FinishReason = ChatFinishReason.Stop
        };
    }
}
