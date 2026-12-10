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
    public int MaxTokensPerChunk { get; set; } = 450;
    public int OverlapTokens { get; set; } = 60;
    public string SeedDirectory { get; set; } = "../../docs/runbooks";
    public string StorageBackend { get; set; } = "Memory";
    public string? PostgresConnectionString { get; set; }
    public int RequestTimeoutSeconds { get; set; } = 15;
}
