namespace IncidentAnalyzer.Api.Configuration;

/// <summary>
/// Configuration options for selecting and tuning the active <see cref="Microsoft.Extensions.AI.IChatClient"/> provider.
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
    public int MaxOutputTokens { get; set; } = 1024;
}
