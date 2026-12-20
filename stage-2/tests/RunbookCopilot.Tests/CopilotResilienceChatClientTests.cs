using System.Net;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.AI;
using RunbookCopilot.Api.Configuration;

namespace RunbookCopilot.Tests;

public sealed class CopilotResilienceChatClientTests
{
    private sealed class ClientError(string message) : Exception(message);

    private sealed class ServerError(string message) : Exception(message);

    private sealed class ScriptedChatClient(
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> handler) : IChatClient
    {
        public List<string?> SeenModels { get; } = [];

        public void Dispose()
        {
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            SeenModels.Add(options?.ModelId);
            return handler(messages, options, cancellationToken);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType.IsInstanceOfType(this) ? this : null;

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void IsTransient_ReturnsFalse_ForNonTransientClientError404()
    {
        var ex = new ClientError("404 models/gemini-flash-lite-latest is not found for API version v1beta.");

        Assert.False(CopilotResilienceChatClient.IsTransient(ex, CancellationToken.None));
    }

    [Theory]
    [InlineData("429 Too Many Requests")]
    [InlineData("408 Request Timeout")]
    [InlineData("RESOURCE_EXHAUSTED: quota exceeded")]
    public void IsTransient_ReturnsTrue_ForRetryableClientError(string message)
    {
        var ex = new ClientError(message);

        Assert.True(CopilotResilienceChatClient.IsTransient(ex, CancellationToken.None));
    }

    [Fact]
    public void IsTransient_ReturnsTrue_ForServerError()
    {
        var ex = new ServerError("503 Service Unavailable");

        Assert.True(CopilotResilienceChatClient.IsTransient(ex, CancellationToken.None));
    }

    [Fact]
    public void IsTransient_ReturnsFalse_WhenCallerCancellationTokenIsCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var ex = new ServerError("503 Service Unavailable");

        Assert.False(CopilotResilienceChatClient.IsTransient(ex, cts.Token));
    }

    [Fact]
    public async Task GetResponseAsync_FallsBackToFallbackModel_OnTransient503()
    {
        var inner = new ScriptedChatClient((_, options, _) =>
        {
            if (options?.ModelId != "gemini-fallback")
            {
                throw new HttpRequestException("Upstream unavailable", null, HttpStatusCode.ServiceUnavailable);
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fallback answer [1]")));
        });

        var options = Options.Create(new CopilotOptions
        {
            ChatModelId = "gemini-primary",
            FallbackChatModelId = "gemini-fallback"
        });

        var client = new CopilotResilienceChatClient(
            inner,
            options,
            NullLogger<CopilotResilienceChatClient>.Instance,
            (_, _) => Task.CompletedTask);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Check runbook")],
            new ChatOptions { ModelId = "gemini-primary" });

        Assert.Equal("Fallback answer [1]", response.Text);
        Assert.Equal(["gemini-primary", "gemini-fallback"], inner.SeenModels);
    }

    [Fact]
    public async Task GetResponseAsync_FastFailsWithoutFallback_OnClientError404()
    {
        var inner = new ScriptedChatClient((_, _, _) =>
            throw new ClientError("404 models/missing-model is not found"));

        var options = Options.Create(new CopilotOptions
        {
            ChatModelId = "missing-model",
            FallbackChatModelId = "gemini-fallback"
        });

        var client = new CopilotResilienceChatClient(
            inner,
            options,
            NullLogger<CopilotResilienceChatClient>.Instance,
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<ClientError>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Check runbook")],
                new ChatOptions { ModelId = "missing-model" }));

        Assert.Equal(["missing-model"], inner.SeenModels);
    }
}
