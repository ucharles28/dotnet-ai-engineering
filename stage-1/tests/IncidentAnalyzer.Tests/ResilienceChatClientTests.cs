using System.Net;
using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Api.Configuration;
using IncidentAnalyzer.Tests.Fakes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Tests;

public sealed class ResilienceChatClientTests
{
    [Fact]
    public async Task GetResponseAsync_RetriesTransient503_AndSucceedsOnPrimary()
    {
        var fake = new FakeChatClient();
        fake.EnqueueException(new HttpRequestException("Service Unavailable", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueResponse("Recovered after retry", modelId: "gemini-3.6-flash");

        var delays = new List<TimeSpan>();
        var client = CreateResilientClient(fake, delays);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { ModelId = "gemini-3.6-flash" });

        Assert.Equal("Recovered after retry", response.Text);
        Assert.Equal(2, fake.CallCount);
        Assert.Single(delays);
    }

    [Fact]
    public async Task GetResponseAsync_FallsBackToFallbackModel_AfterPrimaryExhaustsRetries()
    {
        var fake = new FakeChatClient();
        fake.EnqueueException(new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueException(new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueException(new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueResponse("Served by fallback", modelId: "gemini-3.5-flash");

        var delays = new List<TimeSpan>();
        var client = CreateResilientClient(fake, delays, maxRetries: 2, fallbackModelId: "gemini-3.5-flash");

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { ModelId = "gemini-3.6-flash" });

        Assert.Equal("Served by fallback", response.Text);
        Assert.Equal(4, fake.CallCount);
        Assert.Equal(2, delays.Count);
        Assert.Equal("gemini-3.6-flash", fake.Invocations[0].Options?.ModelId);
        Assert.Equal("gemini-3.5-flash", fake.Invocations[3].Options?.ModelId);
    }

    [Fact]
    public async Task GetResponseAsync_DoesNotRetryOrFallback_OnNonTransient400()
    {
        var fake = new FakeChatClient();
        fake.EnqueueException(new HttpRequestException("Bad Request", null, HttpStatusCode.BadRequest));

        var delays = new List<TimeSpan>();
        var client = CreateResilientClient(fake, delays);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "ping")],
                new ChatOptions { ModelId = "gemini-3.6-flash" }));

        Assert.Equal(1, fake.CallCount);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task GetStreamingResponseAsync_FallsBackBeforeFirstToken_OnTransientFailure()
    {
        var fake = new FakeChatClient();
        fake.EnqueueStreamException(new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueStreamException(new HttpRequestException("503", null, HttpStatusCode.ServiceUnavailable));
        fake.EnqueueStreamTokens("OK", "-fallback");

        var delays = new List<TimeSpan>();
        var client = CreateResilientClient(fake, delays, maxRetries: 1, fallbackModelId: "gemini-3.5-flash");

        var collected = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "ping")],
            new ChatOptions { ModelId = "gemini-3.6-flash" }))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                collected.Add(update.Text);
            }
        }

        Assert.Equal(["OK", "-fallback"], collected);
        Assert.Equal(3, fake.CallCount);
        Assert.Single(delays);
        Assert.Equal("gemini-3.5-flash", fake.Invocations[2].Options?.ModelId);
    }

    private static ResilienceChatClient CreateResilientClient(
        FakeChatClient inner,
        List<TimeSpan> recordedDelays,
        int maxRetries = 2,
        string fallbackModelId = "gemini-3.5-flash")
    {
        var options = Options.Create(new AiOptions
        {
            Provider = "Fake",
            ModelId = "gemini-3.6-flash",
            FallbackModelId = fallbackModelId,
            MaxRetries = maxRetries,
            RetryBaseDelayMs = 100
        });

        return new ResilienceChatClient(
            inner,
            options,
            NullLogger<ResilienceChatClient>.Instance,
            (delay, _) =>
            {
                recordedDelays.Add(delay);
                return Task.CompletedTask;
            });
    }
}
