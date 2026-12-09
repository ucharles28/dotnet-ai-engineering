using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace RunbookCopilot.Api.AI;

/// <summary>
/// Deterministic offline <see cref="IEmbeddingGenerator{TInput, TEmbedding}"/> using L2-normalized
/// word and character-trigram feature hashing so ingestion and similarity search work without external API calls.
/// </summary>
public sealed class MockEmbeddingGenerator(string modelId, int defaultDimensions = 768)
    : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly EmbeddingGeneratorMetadata _metadata =
        new("Mock", new Uri("http://localhost/mock"), modelId, defaultDimensions);

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var dims = Math.Max(16, options?.Dimensions ?? defaultDimensions);
        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        long totalTokens = 0;

        foreach (var value in values)
        {
            var text = value ?? string.Empty;
            totalTokens += Math.Max(1, text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
            embeddings.Add(new Embedding<float>(ComputeNormalizedVector(text, dims))
            {
                ModelId = options?.ModelId ?? modelId
            });
        }

        embeddings.Usage = new UsageDetails
        {
            InputTokenCount = totalTokens,
            TotalTokenCount = totalTokens
        };

        return Task.FromResult(embeddings);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this)
            ? this
            : serviceType == typeof(EmbeddingGeneratorMetadata)
                ? _metadata
                : null;

    public void Dispose()
    {
    }

    private static float[] ComputeNormalizedVector(string text, int dimensions)
    {
        var vector = new float[dimensions];
        var normalized = text.ToLowerInvariant();
        var tokens = normalized.Split(
            [' ', '\t', '\r', '\n', ',', '.', ':', ';', '(', ')', '[', ']', '`', '#', '*', '/', '\\'],
            StringSplitOptions.RemoveEmptyEntries);

        foreach (var token in tokens)
        {
            AccumulateFeature(vector, $"w:{token}", 1.0f);

            if (token.Length >= 3)
            {
                for (var i = 0; i <= token.Length - 3; i++)
                {
                    AccumulateFeature(vector, $"g:{token.Substring(i, 3)}", 0.35f);
                }
            }
        }

        double sumSquares = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            sumSquares += vector[i] * vector[i];
        }

        if (sumSquares > 0)
        {
            var invNorm = (float)(1.0 / Math.Sqrt(sumSquares));
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] *= invNorm;
            }
        }
        else
        {
            vector[0] = 1.0f;
        }

        return vector;
    }

    private static void AccumulateFeature(float[] vector, string feature, float weight)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(feature));
        var index = (int)(BitConverter.ToUInt32(hash, 0) % (uint)vector.Length);
        var sign = (hash[4] & 1) == 0 ? 1.0f : -1.0f;
        vector[index] += sign * weight;
    }
}
