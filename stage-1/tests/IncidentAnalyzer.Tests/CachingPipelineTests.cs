using IncidentAnalyzer.Api.AI;
using IncidentAnalyzer.Tests.Fakes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IncidentAnalyzer.Tests;

public sealed class CachingPipelineTests
{
    [Fact]
    public async Task DistributedCacheMiddleware_ReturnsCachedResponse_OnRepeatedIdenticalRequest()
    {
        var fake = new FakeChatClient();
        fake.EnqueueResponse("Cached SRE response", modelId: "gemini-3.6-flash");

        var memoryCache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var failOpenCache = new FailOpenDistributedCache(
            memoryCache,
            TimeSpan.FromMinutes(5),
            NullLogger<FailOpenDistributedCache>.Instance);

        IChatClient client = new ChatClientBuilder(fake)
            .UseDistributedCache(failOpenCache)
            .Build();

        ChatMessage[] messages =
        [
            new(ChatRole.System, "Analyze incident."),
            new(ChatRole.User, "ERROR TXN-88412 HTTP 504")
        ];
        var options = new ChatOptions { ModelId = "gemini-3.6-flash", Temperature = 0.1f };

        var first = await client.GetResponseAsync(messages, options);
        var second = await client.GetResponseAsync(messages, options);

        Assert.Equal("Cached SRE response", first.Text);
        Assert.Equal("Cached SRE response", second.Text);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task FailOpenDistributedCache_AllowsRequestsToProceed_WhenBackingCacheThrows()
    {
        var fake = new FakeChatClient();
        fake.EnqueueResponse("Response 1");
        fake.EnqueueResponse("Response 2");

        var failingCache = new FailOpenDistributedCache(
            new ThrowingDistributedCache(),
            TimeSpan.FromMinutes(5),
            NullLogger<FailOpenDistributedCache>.Instance);

        IChatClient client = new ChatClientBuilder(fake)
            .UseDistributedCache(failingCache)
            .Build();

        var first = await client.GetResponseAsync("ERROR TXN-88412");
        var second = await client.GetResponseAsync("ERROR TXN-88412");

        Assert.Equal("Response 1", first.Text);
        Assert.Equal("Response 2", second.Text);
        Assert.Equal(2, fake.CallCount);
    }

    private sealed class ThrowingDistributedCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new InvalidOperationException("Redis connection refused.");
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("Redis connection refused.");
        public void Refresh(string key) => throw new InvalidOperationException("Redis connection refused.");
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("Redis connection refused.");
        public void Remove(string key) => throw new InvalidOperationException("Redis connection refused.");
        public Task RemoveAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("Redis connection refused.");
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new InvalidOperationException("Redis connection refused.");
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw new InvalidOperationException("Redis connection refused.");
    }
}
