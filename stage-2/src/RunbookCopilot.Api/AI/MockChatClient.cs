using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace RunbookCopilot.Api.AI;

/// <summary>
/// Deterministic offline <see cref="IChatClient"/> that produces grounded responses citing retrieved
/// <c>&lt;runbook_sources&gt;</c> indices for testing buffered and SSE streaming RAG flows.
/// </summary>
internal sealed partial class MockChatClient(string modelId) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var answer = BuildGroundedAnswer(messages);
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, answer))
        {
            ModelId = options?.ModelId ?? modelId,
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails
            {
                InputTokenCount = 340,
                OutputTokenCount = 72,
                TotalTokenCount = 412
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
        var answer = BuildGroundedAnswer(messages);

        const int chunkSize = 20;
        for (var i = 0; i < answer.Length; i += chunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = answer.Substring(i, Math.Min(chunkSize, answer.Length - i));

            yield return new ChatResponseUpdate(ChatRole.Assistant, slice)
            {
                ModelId = activeModel
            };

            await Task.Delay(15, cancellationToken);
        }

        yield return new ChatResponseUpdate(
            ChatRole.Assistant,
            [
                new UsageContent(new UsageDetails
                {
                    InputTokenCount = 340,
                    OutputTokenCount = 72,
                    TotalTokenCount = 412
                })
            ])
        {
            ModelId = activeModel,
            FinishReason = ChatFinishReason.Stop
        };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private static string BuildGroundedAnswer(IEnumerable<ChatMessage> messages)
    {
        var userText = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var matches = SourceTagRegex().Matches(userText);

        if (matches.Count == 0)
        {
            return "INSUFFICIENT_RUNBOOK_EVIDENCE: No matching runbook sources were supplied to answer this question.";
        }

        var firstFile = matches[0].Groups["file"].Value;
        var firstSection = matches[0].Groups["section"].Value;

        if (matches.Count >= 2)
        {
            var secondSection = matches[1].Groups["section"].Value;
            return $"Based on **{firstFile}** (`{firstSection}`), follow the documented operational verification and remediation steps before altering ledger balances [1]. Additionally, review `{secondSection}` for follow-up reconciliation checks and audit requirements [2].";
        }

        return $"Based on **{firstFile}** (`{firstSection}`), follow the documented operational verification and safe remediation steps before taking any ledger action [1].";
    }

    [GeneratedRegex(@"<source index=""(?<idx>\d+)"" file=""(?<file>[^""]+)"" section=""(?<section>[^""]+)""", RegexOptions.Compiled)]
    private static partial Regex SourceTagRegex();
}
