using System.Runtime.CompilerServices;
using System.Text.Json;
using IncidentAnalyzer.Api.Domain;
using Microsoft.Extensions.AI;

namespace IncidentAnalyzer.Api.AI;

/// <summary>
/// Deterministic offline <see cref="IChatClient"/> for testing SSE streaming and structured outputs without an external LLM key.
/// </summary>
internal sealed class MockChatClient(string modelId) : IChatClient
{
    private readonly ChatClientMetadata _metadata = new("Mock", new Uri("http://localhost/mock"), modelId);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages as IList<ChatMessage> ?? [.. messages];

        if (options?.Tools is { Count: > 0 })
        {
            return Task.FromResult(HandleToolConversation(messageList, options));
        }

        var text = options?.ResponseFormat is ChatResponseFormatJson
            ? BuildSyntheticStructuredJson(messageList)
            : BuildSyntheticAnalysis(messageList);

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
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

    private static string BuildSyntheticStructuredJson(IEnumerable<ChatMessage> messages)
    {
        var lastUserMessage = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        if (lastUserMessage.Contains("SIMULATE_MALFORMED_JSON", StringComparison.Ordinal))
        {
            return "{ not valid json";
        }

        var logLower = lastUserMessage.ToLowerInvariant();
        IncidentRecord record;

        if (logLower.Contains("txn-90127") || logLower.Contains("idem-77a9c1") || logLower.Contains("payload_mismatch"))
        {
            record = new IncidentRecord(
                ErrorCategory: ErrorCategory.IdempotencyConflict,
                Severity: Severity.Medium,
                AffectedChannel: AffectedChannel.MobileBanking,
                RootCauseSummary: "Retry storm reused idempotency key with a mismatched SHA-256 request payload hash.",
                CustomerAndLedgerImpact: "Duplicate debit prevented via HTTP 409 Conflict; original transfer outcome needs verification.",
                SuggestedAction: "Query the original transfer by correlation ID and return its authoritative status.",
                RequiresHumanReview: false,
                Confidence: 0.94,
                ReferencedTransactionIds: ["TXN-90127", "idem-77a9c1"]);
        }
        else if (logLower.Contains("txn-77204") || logLower.Contains("de39=91") || logLower.Contains("declined_de39_91"))
        {
            record = new IncidentRecord(
                ErrorCategory: ErrorCategory.SwitchDecline,
                Severity: Severity.High,
                AffectedChannel: AffectedChannel.PosAcquiring,
                RootCauseSummary: "Upstream card switch returned ISO-8583 DE39=91 (Issuer or switch inoperative) after 4210ms.",
                CustomerAndLedgerImpact: "Authorization declined upstream while local memo-hold HLD-33910 remains open pending reversal.",
                SuggestedAction: "Verify automated hold release for HLD-33910 and monitor Switch-B heartbeat.",
                RequiresHumanReview: true,
                Confidence: 0.93,
                ReferencedTransactionIds: ["TXN-77204", "HLD-33910"]);
        }
        else
        {
            var confirmedCredited = lastUserMessage.Contains("ConfirmedCredited", StringComparison.OrdinalIgnoreCase);
            record = new IncidentRecord(
                ErrorCategory: ErrorCategory.UpstreamTimeout,
                Severity: confirmedCredited ? Severity.Medium : Severity.High,
                AffectedChannel: AffectedChannel.NipOutward,
                RootCauseSummary: "NIBSS outward FundTransferSingleCredit returned HTTP 504 Gateway Timeout after 30012ms post-debit.",
                CustomerAndLedgerImpact: confirmedCredited
                    ? "Account ****4821 debited 245,000.00 NGN; delayed NIBSS TSQ subsequently returned ConfirmedCredited, so funds were credited."
                    : "Customer account debited 245,000.00 NGN with UNKNOWN settlement status and reconciliation risk.",
                SuggestedAction: confirmedCredited
                    ? "Do NOT reverse TXN-88412; reconcile and close the incident using TSQ confirmation sessionId=000014261208101604."
                    : "Run an idempotent Transaction Status Query (TSQ) for NIP-20261208-88412 before any reversal or retry.",
                RequiresHumanReview: true,
                Confidence: 0.96,
                ReferencedTransactionIds: ["TXN-88412", "NIP-20261208-88412"]);
        }

        return JsonSerializer.Serialize(record, IncidentAnalysisService.SerializerOptions);
    }

    private ChatResponse HandleToolConversation(IList<ChatMessage> messages, ChatOptions options)
    {
        var activeModel = options.ModelId ?? modelId;
        var toolResults = messages
            .SelectMany(m => m.Contents)
            .OfType<FunctionResultContent>()
            .ToList();

        if (toolResults.Count == 0)
        {
            var userText = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
            var (transferId, channel) = InferMockQueryParameters(userText);

            AIContent[] toolCalls =
            [
                new FunctionCallContent("call-1", "LookupTransferById", new Dictionary<string, object?> { ["transferId"] = transferId }),
                new FunctionCallContent("call-2", "GetTransferRetryHistory", new Dictionary<string, object?> { ["transferId"] = transferId }),
                new FunctionCallContent("call-3", "GetChannelErrorSummary", new Dictionary<string, object?> { ["channel"] = channel })
            ];

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, toolCalls))
            {
                ModelId = activeModel,
                FinishReason = ChatFinishReason.ToolCalls,
                Usage = new UsageDetails { InputTokenCount = 110, OutputTokenCount = 42, TotalTokenCount = 152 }
            };
        }

        var joinedResults = string.Join(" | ", toolResults.Select(r => r.Result?.ToString() ?? string.Empty));
        var summary = $"Ledger diagnostic checks completed across {toolResults.Count} tool calls. Observed ledger evidence: {joinedResults}";

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, summary))
        {
            ModelId = activeModel,
            FinishReason = ChatFinishReason.Stop,
            Usage = new UsageDetails { InputTokenCount = 240, OutputTokenCount = 85, TotalTokenCount = 325 }
        };
    }

    private static (string TransferId, string Channel) InferMockQueryParameters(string userText)
    {
        if (userText.Contains("TXN-90127", StringComparison.OrdinalIgnoreCase) ||
            userText.Contains("idempotency", StringComparison.OrdinalIgnoreCase))
        {
            return ("TXN-90127", "MobileBanking");
        }

        if (userText.Contains("TXN-77204", StringComparison.OrdinalIgnoreCase) ||
            userText.Contains("91", StringComparison.OrdinalIgnoreCase))
        {
            return ("TXN-77204", "POS-Acquiring");
        }

        return ("TXN-88412", "NIP-Outward");
    }
}
