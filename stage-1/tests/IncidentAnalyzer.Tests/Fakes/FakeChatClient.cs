using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace IncidentAnalyzer.Tests.Fakes;

public sealed class FakeChatClient : IChatClient
{
    private readonly Queue<Func<IList<ChatMessage>, ChatOptions?, ChatResponse>> _responseHandlers = new();
    private readonly Queue<Func<IList<ChatMessage>, ChatOptions?, IAsyncEnumerable<ChatResponseUpdate>>> _streamHandlers = new();

    public List<(IList<ChatMessage> Messages, ChatOptions? Options)> Invocations { get; } = [];
    public int CallCount => Invocations.Count;

    public void EnqueueResponse(string text, string? modelId = "fake-model", long inputTokens = 50, long outputTokens = 25)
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

    public void EnqueueResponse(ChatResponse response) =>
        _responseHandlers.Enqueue((_, _) => response);

    public void EnqueueHandler(Func<IList<ChatMessage>, ChatOptions?, ChatResponse> handler) =>
        _responseHandlers.Enqueue(handler);

    public void EnqueueException(Exception exception) =>
        _responseHandlers.Enqueue((_, _) => throw exception);

    public void EnqueueStreamTokens(params string[] tokens)
    {
        _streamHandlers.Enqueue((_, options) => YieldTokens(tokens, options?.ModelId ?? "fake-model"));
    }

    public void EnqueueStreamException(Exception exception)
    {
        _streamHandlers.Enqueue((_, _) => ThrowImmediately(exception));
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
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThrowImmediately(Exception exception)
    {
        await Task.Yield();
        throw exception;
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }
}
