using System.ClientModel;
using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using RunbookCopilot.Api.Configuration;

namespace RunbookCopilot.Api.AI;

/// <summary>
/// Delegating chat client adding a transient retry (500 ms backoff) and automatic fallback
/// to <see cref="CopilotOptions.FallbackChatModelId"/> for buffered and pre-first-token streaming calls.
/// </summary>
public sealed class CopilotResilienceChatClient(
    IChatClient innerClient,
    IOptions<CopilotOptions> copilotOptions,
    ILogger<CopilotResilienceChatClient> logger,
    Func<TimeSpan, CancellationToken, Task>? delayAsync = null) : DelegatingChatClient(innerClient)
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);
    private readonly CopilotOptions _options = copilotOptions.Value;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync = delayAsync ?? Task.Delay;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages as IList<ChatMessage> ?? [.. messages];

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await base.GetResponseAsync(messageList, options, cancellationToken);
            }
            catch (Exception ex) when (CanFallback(options, ex, cancellationToken))
            {
                logger.LogWarning(
                    ex,
                    "Primary model {PrimaryModel} hit transient error; falling back directly to {FallbackModel}.",
                    ResolveModelId(options),
                    _options.FallbackChatModelId);

                var fallbackOptions = CloneWithModel(options, _options.FallbackChatModelId);
                return await base.GetResponseAsync(messageList, fallbackOptions, cancellationToken);
            }
            catch (Exception ex) when (attempt < 1 && IsTransient(ex, cancellationToken))
            {
                logger.LogWarning(
                    ex,
                    "Transient AI error on model {ModelId}; retrying once in {DelayMs} ms.",
                    ResolveModelId(options),
                    RetryDelay.TotalMilliseconds);

                await _delayAsync(RetryDelay, cancellationToken);
            }
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var messageList = messages as IList<ChatMessage> ?? [.. messages];
        var activeOptions = options;
        var usingFallback = false;

        for (var attempt = 0; ; attempt++)
        {
            var enumerator = base.GetStreamingResponseAsync(messageList, activeOptions, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            var yieldedAnyChunk = false;
            try
            {
                while (true)
                {
                    bool hasNext;
                    try
                    {
                        hasNext = await enumerator.MoveNextAsync();
                    }
                    catch (Exception ex) when (!yieldedAnyChunk && !usingFallback && CanFallback(activeOptions, ex, cancellationToken))
                    {
                        logger.LogWarning(
                            ex,
                            "Primary model {PrimaryModel} hit transient streaming error before first token; falling back directly to {FallbackModel}.",
                            ResolveModelId(activeOptions),
                            _options.FallbackChatModelId);

                        activeOptions = CloneWithModel(activeOptions, _options.FallbackChatModelId);
                        usingFallback = true;
                        goto NextAttempt;
                    }
                    catch (Exception ex) when (!yieldedAnyChunk && attempt < 1 && IsTransient(ex, cancellationToken))
                    {
                        logger.LogWarning(
                            ex,
                            "Transient AI streaming error on model {ModelId} before first token; retrying once in {DelayMs} ms.",
                            ResolveModelId(activeOptions),
                            RetryDelay.TotalMilliseconds);

                        await _delayAsync(RetryDelay, cancellationToken);
                        goto NextAttempt;
                    }

                    if (!hasNext)
                    {
                        yield break;
                    }

                    yieldedAnyChunk = true;
                    yield return enumerator.Current;
                }
            }
            finally
            {
                await enumerator.DisposeAsync();
            }

        NextAttempt:;
        }
    }

    internal static bool IsTransient(Exception ex, CancellationToken callerCancellationToken)
    {
        if (callerCancellationToken.IsCancellationRequested)
        {
            return false;
        }

        if (ex is TimeoutException or OperationCanceledException)
        {
            return true;
        }

        if (ex is HttpRequestException httpEx)
        {
            return httpEx.StatusCode is null || IsTransientStatusCode((int)httpEx.StatusCode.Value);
        }

        if (ex is ClientResultException clientEx)
        {
            return IsTransientStatusCode(clientEx.Status);
        }

        if (string.Equals(ex.GetType().Name, "ServerError", StringComparison.Ordinal))
        {
            return true;
        }

        if (string.Equals(ex.GetType().Name, "ClientError", StringComparison.Ordinal))
        {
            return ex.Message.Contains("429", StringComparison.Ordinal) ||
                   ex.Message.Contains("408", StringComparison.Ordinal) ||
                   ex.Message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase);
        }

        var message = ex.Message;
        if (message.Contains("503", StringComparison.Ordinal) ||
            message.Contains("429", StringComparison.Ordinal) ||
            message.Contains("504", StringComparison.Ordinal) ||
            message.Contains("Deadline expired", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("RESOURCE_EXHAUSTED", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("UNAVAILABLE", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("overloaded", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ex.InnerException is not null && IsTransient(ex.InnerException, callerCancellationToken);
    }

    private static bool IsTransientStatusCode(int statusCode) =>
        statusCode is (int)HttpStatusCode.RequestTimeout
            or 429
            or (int)HttpStatusCode.InternalServerError
            or (int)HttpStatusCode.BadGateway
            or (int)HttpStatusCode.ServiceUnavailable
            or (int)HttpStatusCode.GatewayTimeout;

    private bool CanFallback(ChatOptions? options, Exception ex, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.FallbackChatModelId))
        {
            return false;
        }

        var currentModel = ResolveModelId(options);
        if (string.Equals(currentModel, _options.FallbackChatModelId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsTransient(ex, cancellationToken);
    }

    private string ResolveModelId(ChatOptions? options) =>
        !string.IsNullOrWhiteSpace(options?.ModelId) ? options.ModelId : _options.ChatModelId;

    private static ChatOptions CloneWithModel(ChatOptions? options, string modelId)
    {
        var cloned = options?.Clone() ?? new ChatOptions();
        cloned.ModelId = modelId;
        return cloned;
    }
}
