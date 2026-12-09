using System.ClientModel;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Api.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OpenAI;

namespace IncidentAnalyzer.Api.AI;

/// <summary>
/// Registers configuration-driven <see cref="IChatClient"/> providers and the AI middleware pipeline.
/// </summary>
public static class ChatClientRegistration
{
    public static IServiceCollection AddIncidentAiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<AiOptions>(configuration.GetSection(AiOptions.SectionName));

        services.AddChatClient(sp => CreateInnerClient(sp))
            .UseFunctionInvocation(configure: client => client.MaximumIterationsPerRequest = 5)
            .UseLogging();

        services.AddSingleton<MockLedgerStore>();
        services.AddSingleton<LedgerDiagnosticTools>();
        services.AddScoped<IncidentAnalysisService>();
        services.AddScoped<IncidentInvestigationService>();

        return services;
    }

    private static IChatClient CreateInnerClient(IServiceProvider serviceProvider)
    {
        var options = serviceProvider.GetRequiredService<IOptions<AiOptions>>().Value;

        return options.Provider.Trim().ToLowerInvariant() switch
        {
            "gemini" => CreateGeminiClient(options),
            "openai" => CreateOpenAiClient(options),
            "ollama" => CreateOllamaClient(options),
            "mock" => new MockChatClient(options.ModelId),
            var unknown => throw new InvalidOperationException(
                $"Unsupported AI:Provider '{unknown}'. Valid values: Gemini, OpenAI, Ollama, Mock.")
        };
    }

    private static IChatClient CreateGeminiClient(AiOptions options)
    {
        var apiKey = FirstNonEmpty(options.ApiKey, Environment.GetEnvironmentVariable("GEMINI_API_KEY"));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "Gemini API key is missing. Set it via: dotnet user-secrets set \"AI:ApiKey\" \"<YOUR_KEY>\" --project stage-1/src/IncidentAnalyzer.Api");
        }

        var httpOptions = new Google.GenAI.Types.HttpOptions
        {
            Timeout = Math.Max(1, options.RequestTimeoutSeconds) * 1000,
            RetryOptions = new Google.GenAI.Types.HttpRetryOptions
            {
                Attempts = 2,
                InitialDelay = 1.0,
                MaxDelay = 3.0
            }
        };

        return new Google.GenAI.Client(apiKey: apiKey, httpOptions: httpOptions).AsIChatClient(options.ModelId);
    }

    private static IChatClient CreateOpenAiClient(AiOptions options)
    {
        var apiKey = FirstNonEmpty(options.ApiKey, Environment.GetEnvironmentVariable("OPENAI_API_KEY"));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "OpenAI API key is missing. Set AI:ApiKey in user secrets or OPENAI_API_KEY in the environment.");
        }

        var clientOptions = new OpenAIClientOptions();
        if (!string.IsNullOrWhiteSpace(options.Endpoint))
        {
            clientOptions.Endpoint = new Uri(options.Endpoint);
        }

        return new OpenAIClient(new ApiKeyCredential(apiKey), clientOptions)
            .GetChatClient(options.ModelId)
            .AsIChatClient();
    }

    private static IChatClient CreateOllamaClient(AiOptions options)
    {
        var endpoint = string.IsNullOrWhiteSpace(options.Endpoint)
            ? "http://localhost:11434"
            : options.Endpoint;

        return new OllamaApiClient(new Uri(endpoint), options.ModelId);
    }

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}
