using Microsoft.Extensions.AI;

namespace RunbookCopilot.Api.Configuration;

/// <summary>
/// Configuration options for the Stage 2 Runbook & Postmortem RAG Copilot.
/// </summary>
public sealed class CopilotOptions
{
    public const string SectionName = "Copilot";

    public string Provider { get; set; } = "Gemini";
    public string ChatModelId { get; set; } = "gemini-3.6-flash";
    public string FallbackChatModelId { get; set; } = "gemini-3.5-flash";
    public string EmbeddingModelId { get; set; } = "gemini-embedding-001";
    public int EmbeddingDimensions { get; set; } = 768;
    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
    public float Temperature { get; set; } = 0.1f;
    public int MaxOutputTokens { get; set; } = 4096;
    public string? ReasoningEffort { get; set; } = "Low";
    public int MaxTokensPerChunk { get; set; } = 450;
    public int OverlapTokens { get; set; } = 60;
    public string SeedDirectory { get; set; } = "../../docs/runbooks";
    public string StorageBackend { get; set; } = "Memory";
    public string? PostgresConnectionString { get; set; }
    public int RequestTimeoutSeconds { get; set; } = 20;

    public ChatOptions ToChatOptions()
    {
        var chatOptions = new ChatOptions
        {
            ModelId = ChatModelId,
            Temperature = Temperature,
            MaxOutputTokens = MaxOutputTokens
        };

        if (!string.IsNullOrWhiteSpace(ReasoningEffort) &&
            Enum.TryParse<ReasoningEffort>(ReasoningEffort.Trim(), ignoreCase: true, out var effort))
        {
            chatOptions.Reasoning = new ReasoningOptions { Effort = effort };
        }

        return chatOptions;
    }
}
