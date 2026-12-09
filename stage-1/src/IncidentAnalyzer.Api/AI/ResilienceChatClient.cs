using System.ClientModel;
using System.Net;
using System.Runtime.CompilerServices;
using IncidentAnalyzer.Api.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Api.AI;

/// <summary>
/// Delegating chat client adding exponential-backoff retries on transient upstream failures
/// (e.g., HTTP 503/429/504/timeout) and automatic fallback to <see cref="AiOptions.FallbackModelId"/>.
/// </summary>
public sealed class ResilienceChatClient(
    IChatClient innerClient,
    IOptions<AiOptions> aiOptions,
    ILogger<ResilienceChatClient> logger,
    Func<TimeSpan, CancellationToken, Task>? delayAsync = null) : DelegatingChatClient(innerClient)
{
    private readonly AiOptions _options = aiOptions.Value;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync = delayAsync ?? Task.Delay;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages as IList<ChatMessage> ?? [.. messages];
        var maxRetries = Math.Max(0, _options.MaxRetries);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await base.GetResponseAsync(messageList, options, cancellationToken);
            }
            catch (Exception ex) when (attempt < maxRetries && IsTransient(ex, cancellationToken))
            {
                var delay = ComputeBackoff(attempt);
                logger.LogWarning(
                    ex,
                    "Transient AI error on model {ModelId} (attempt {Attempt}/{MaxAttempts}); retrying in {DelayMs} ms.",
                    ResolveModelId(options),
                    attempt + 1,
                    maxRetries + 1,
                    delay.TotalMilliseconds);

                await _delayAsync(delay, cancellationToken);
            }
            catch (Exception ex) when (CanFallback(options, ex, cancellationToken))
            {
                var fallbackOptions = CloneWithModel(options, _options.FallbackModelId);
                logger.LogWarning(
                    ex,
                    "Primary model {PrimaryModel} exhausted retries; falling back to {FallbackModel}.",
                    ResolveModelId(options),
                    _options.FallbackModelId);

                return await base.GetResponseAsync(messageList, fallbackOptions, cancellationToken);
            }
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var messageList = messages as IList<ChatMessage> ?? [.. messages];
        var maxRetries = Math.Max(0, _options.MaxRetries);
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
                    catch (Exception ex) when (!yieldedAnyChunk && attempt < maxRetries && IsTransient(ex, cancellationToken))
                    {
                        var delay = ComputeBackoff(attempt);
                        logger.LogWarning(
                            ex,
                            "Transient AI streaming error on model {ModelId} before first token (attempt {Attempt}/{MaxAttempts}); retrying in {DelayMs} ms.",
                            ResolveModelId(activeOptions),
                            attempt + 1,
                            maxRetries + 1,
                            delay.TotalMilliseconds);

                        await _delayAsync(delay, cancellationToken);
                        goto NextAttempt;
                    }
                    catch (Exception ex) when (!yieldedAnyChunk && !usingFallback && CanFallback(activeOptions, ex, cancellationToken))
                    {
                        logger.LogWarning(
                            ex,
                            "Primary model {PrimaryModel} failed before first token; falling back to {FallbackModel}.",
                            ResolveModelId(activeOptions),
                            _options.FallbackModelId);

                        activeOptions = CloneWithModel(activeOptions, _options.FallbackModelId);
                        usingFallback = true;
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

        if (ex is TimeoutException)
        {
            return true;
        }

        if (ex is OperationCanceledException)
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

        var typeName = ex.GetType().Name;
        if (string.Equals(typeName, "ServerError", StringComparison.Ordinal))
        {
            return true;
        }

        var message = ex.Message;
        if (message.Contains("503", StringComparison.Ordinal) ||
            message.Contains("429", StringComparison.Ordinal) ||
            message.Contains("504", StringComparison.Ordinal) ||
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
        if (string.IsNullOrWhiteSpace(_options.FallbackModelId))
        {
            return false;
        }

        var currentModel = ResolveModelId(options);
        if (string.Equals(currentModel, _options.FallbackModelId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return IsTransient(ex, cancellationToken);
    }

    private string ResolveModelId(ChatOptions? options) =>
        !string.IsNullOrWhiteSpace(options?.ModelId) ? options.ModelId : _options.ModelId;

    private static ChatOptions CloneWithModel(ChatOptions? options, string modelId)
    {
        var cloned = options?.Clone() ?? new ChatOptions();
        cloned.ModelId = modelId;
        return cloned;
    }

    private TimeSpan ComputeBackoff(int attempt)
    {
        var baseMs = Math.Max(10, _options.RetryBaseDelayMs);
        var multiplier = 1 << Math.Min(attempt, 6);
        return TimeSpan.FromMilliseconds(baseMs * multiplier);
    }
}
