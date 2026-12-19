using System.ClientModel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OpenAI;
using RunbookCopilot.Api.Configuration;
using RunbookCopilot.Api.Ingestion;
using RunbookCopilot.Api.Rag;
using RunbookCopilot.Api.Search;
using RunbookCopilot.Api.Storage;

namespace RunbookCopilot.Api.AI;

/// <summary>
/// Registers provider-agnostic <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/>,
/// <see cref="IChatClient"/>, vector store, and search/ingestion services for the Runbook Copilot API.
/// </summary>
public static class CopilotAiRegistration
{
    private const string DefaultPostgresConnectionString =
        "Host=localhost;Port=5432;Database=runbook_copilot;Username=postgres;Password=postgres";

    public static IServiceCollection AddRunbookCopilotServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<CopilotOptions>(configuration.GetSection(CopilotOptions.SectionName));

        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(CreateEmbeddingGenerator);

        services.AddChatClient(CreateInnerChatClient)
            .UseLogging()
            .Use((inner, sp) => new CopilotResilienceChatClient(
                inner,
                sp.GetRequiredService<IOptions<CopilotOptions>>(),
                sp.GetRequiredService<ILogger<CopilotResilienceChatClient>>()));

        services.AddSingleton<IRunbookStore>(CreateRunbookStore);
        services.AddSingleton<PdfTextExtractor>();
        services.AddScoped<RunbookIngestionService>();
        services.AddScoped<RunbookSearchService>();
        services.AddScoped<RunbookQaService>();

        return services;
    }

    private static IRunbookStore CreateRunbookStore(IServiceProvider sp)
    {
        var options = sp.GetRequiredService<IOptions<CopilotOptions>>().Value;

        return options.StorageBackend.Trim().ToLowerInvariant() switch
        {
            "pgvector" or "postgres" or "postgresql" => new PgVectorRunbookStore(
                string.IsNullOrWhiteSpace(options.PostgresConnectionString)
                    ? DefaultPostgresConnectionString
                    : options.PostgresConnectionString,
                options.EmbeddingDimensions),
            "memory" => new InMemoryRunbookStore(),
            var unknown => throw new InvalidOperationException(
                $"Unsupported Copilot:StorageBackend '{unknown}'. Valid values: Memory, PgVector.")
        };
    }

    private static IEmbeddingGenerator<string, Embedding<float>> CreateEmbeddingGenerator(IServiceProvider sp)
    {
        var options = sp.GetRequiredService<IOptions<CopilotOptions>>().Value;

        return options.Provider.Trim().ToLowerInvariant() switch
        {
            "gemini" => CreateGeminiClient(options).AsIEmbeddingGenerator(options.EmbeddingModelId, options.EmbeddingDimensions),
            "openai" => CreateOpenAiClient(options).GetEmbeddingClient(options.EmbeddingModelId).AsIEmbeddingGenerator(options.EmbeddingDimensions),
            "ollama" => new OllamaApiClient(new Uri(ResolveOllamaEndpoint(options)), options.EmbeddingModelId),
            "mock" => new MockEmbeddingGenerator(options.EmbeddingModelId, options.EmbeddingDimensions),
            var unknown => throw new InvalidOperationException(
                $"Unsupported Copilot:Provider '{unknown}'. Valid values: Gemini, OpenAI, Ollama, Mock.")
        };
    }

    private static IChatClient CreateInnerChatClient(IServiceProvider sp)
    {
        var options = sp.GetRequiredService<IOptions<CopilotOptions>>().Value;

        return options.Provider.Trim().ToLowerInvariant() switch
        {
            "gemini" => CreateGeminiClient(options).AsIChatClient(options.ChatModelId),
            "openai" => CreateOpenAiClient(options).GetChatClient(options.ChatModelId).AsIChatClient(),
            "ollama" => new OllamaApiClient(new Uri(ResolveOllamaEndpoint(options)), options.ChatModelId),
            "mock" => new MockChatClient(options.ChatModelId),
            var unknown => throw new InvalidOperationException(
                $"Unsupported Copilot:Provider '{unknown}'. Valid values: Gemini, OpenAI, Ollama, Mock.")
        };
    }

    private static Google.GenAI.Client CreateGeminiClient(CopilotOptions options)
    {
        var apiKey = FirstNonEmpty(options.ApiKey, Environment.GetEnvironmentVariable("GEMINI_API_KEY"));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "Gemini API key is missing. Set it via: dotnet user-secrets set \"Copilot:ApiKey\" \"<YOUR_KEY>\" --project stage-2/src/RunbookCopilot.Api");
        }

        var httpOptions = new Google.GenAI.Types.HttpOptions
        {
            Timeout = Math.Max(1, options.RequestTimeoutSeconds) * 1000,
            RetryOptions = new Google.GenAI.Types.HttpRetryOptions
            {
                Attempts = 1
            }
        };

        return new Google.GenAI.Client(apiKey: apiKey, httpOptions: httpOptions);
    }

    private static OpenAIClient CreateOpenAiClient(CopilotOptions options)
    {
        var apiKey = FirstNonEmpty(options.ApiKey, Environment.GetEnvironmentVariable("OPENAI_API_KEY"));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "OpenAI API key is missing. Set Copilot:ApiKey in user secrets or OPENAI_API_KEY in the environment.");
        }

        var clientOptions = new OpenAIClientOptions();
        if (!string.IsNullOrWhiteSpace(options.Endpoint))
        {
            clientOptions.Endpoint = new Uri(options.Endpoint);
        }

        return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions);
    }

    private static string ResolveOllamaEndpoint(CopilotOptions options) =>
        string.IsNullOrWhiteSpace(options.Endpoint) ? "http://localhost:11434" : options.Endpoint;

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
