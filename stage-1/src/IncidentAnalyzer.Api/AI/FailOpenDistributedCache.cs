using Microsoft.Extensions.Caching.Distributed;

namespace IncidentAnalyzer.Api.AI;

/// <summary>
/// Wraps an <see cref="IDistributedCache"/> (e.g., Redis) to apply a default TTL and fail open
/// if the cache backend becomes unavailable, ensuring AI analysis stays operational.
/// </summary>
public sealed class FailOpenDistributedCache(
    IDistributedCache inner,
    TimeSpan defaultTtl,
    ILogger<FailOpenDistributedCache> logger) : IDistributedCache
{
    private readonly IDistributedCache _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public byte[]? Get(string key)
    {
        try
        {
            return _inner.Get(key);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache GET failed for key {CacheKey}; failing open.", key);
            return null;
        }
    }

    public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
    {
        try
        {
            return await _inner.GetAsync(key, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache GET failed for key {CacheKey}; failing open.", key);
            return null;
        }
    }

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options)
    {
        try
        {
            _inner.Set(key, value, EnsureTtl(options));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache SET failed for key {CacheKey}; ignoring write.", key);
        }
    }

    public async Task SetAsync(
        string key,
        byte[] value,
        DistributedCacheEntryOptions options,
        CancellationToken token = default)
    {
        try
        {
            await _inner.SetAsync(key, value, EnsureTtl(options), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache SET failed for key {CacheKey}; ignoring write.", key);
        }
    }

    public void Refresh(string key)
    {
        try
        {
            _inner.Refresh(key);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache REFRESH failed for key {CacheKey}; ignoring.", key);
        }
    }

    public async Task RefreshAsync(string key, CancellationToken token = default)
    {
        try
        {
            await _inner.RefreshAsync(key, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache REFRESH failed for key {CacheKey}; ignoring.", key);
        }
    }

    public void Remove(string key)
    {
        try
        {
            _inner.Remove(key);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache REMOVE failed for key {CacheKey}; ignoring.", key);
        }
    }

    public async Task RemoveAsync(string key, CancellationToken token = default)
    {
        try
        {
            await _inner.RemoveAsync(key, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Distributed cache REMOVE failed for key {CacheKey}; ignoring.", key);
        }
    }

    private DistributedCacheEntryOptions EnsureTtl(DistributedCacheEntryOptions options)
    {
        if (options.AbsoluteExpiration is not null ||
            options.AbsoluteExpirationRelativeToNow is not null ||
            options.SlidingExpiration is not null)
        {
            return options;
        }

        return new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = defaultTtl
        };
    }
}
