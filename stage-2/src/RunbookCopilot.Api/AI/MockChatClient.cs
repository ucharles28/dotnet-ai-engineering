using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace RunbookCopilot.Api.AI;

/// <summary>
/// Minimal offline <see cref="IChatClient"/> placeholder so Milestone 1 DI resolves cleanly across all providers.
/// </summary>
internal sealed class MockChatClient(string modelId) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = new ChatResponse(new ChatMessage(
            ChatRole.Assistant,
            "Mock copilot chat response. Grounded RAG Q&A endpoints arrive in Milestone 3."))
        {
            ModelId = options?.ModelId ?? modelId,
            FinishReason = ChatFinishReason.Stop
        };

        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new ChatResponseUpdate(
            ChatRole.Assistant,
            "Mock copilot stream response.")
        {
            ModelId = options?.ModelId ?? modelId,
            FinishReason = ChatFinishReason.Stop
        };
        await Task.CompletedTask;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
