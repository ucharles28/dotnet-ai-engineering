using Microsoft.Extensions.AI;

namespace IncidentAnalyzer.Api.Configuration;

/// <summary>
/// Configuration options for selecting, caching, and hardening the active <see cref="IChatClient"/> provider.
/// </summary>
public sealed class AiOptions
{
    public const string SectionName = "AI";

    public string Provider { get; set; } = "Gemini";
    public string ModelId { get; set; } = "gemini-3.6-flash";
    public string FallbackModelId { get; set; } = "gemini-3.5-flash";
    public string? ApiKey { get; set; }
    public string? Endpoint { get; set; }
    public float Temperature { get; set; } = 0.1f;
    public int MaxOutputTokens { get; set; } = 4096;
    public string? ReasoningEffort { get; set; } = "Low";
    public int RequestTimeoutSeconds { get; set; } = 15;
    public int MaxRetries { get; set; } = 2;
    public int RetryBaseDelayMs { get; set; } = 500;
    public bool CacheEnabled { get; set; } = true;
    public int CacheTtlSeconds { get; set; } = 300;
    public string? RedisConnectionString { get; set; }

    public ChatOptions ToChatOptions()
    {
        var chatOptions = new ChatOptions
        {
            ModelId = ModelId,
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
