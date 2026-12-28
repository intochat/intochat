using System.Collections.Concurrent;
using IntoChat.Sdk.AI.Embeddings;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Tools;

internal sealed class ToolEmbeddingCache(IEmbeddingGenerator<string, Embedding<float>>? embedder = null)
{
    public const int Dimensions = 256;

    private readonly ConcurrentDictionary<string, float[]> _vectors = new(StringComparer.Ordinal);

    public async ValueTask<ReadOnlyMemory<float>> GetToolVectorAsync(AITool tool, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var key = $"{tool.Name}\n{tool.Description}";
        if (_vectors.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var computed = await EmbedTextAsync(key, ct);
        _vectors[key] = computed;
        return computed;
    }

    public async ValueTask<ReadOnlyMemory<float>> EmbedQueryAsync(string query, CancellationToken ct = default)
        => await EmbedTextAsync(query, ct);

    private async Task<float[]> EmbedTextAsync(string text, CancellationToken ct)
    {
        if (embedder is not null)
        {
            var generated = await embedder.GenerateAsync(
                [text],
                new EmbeddingGenerationOptions { Dimensions = Dimensions },
                ct);
            if (generated.Count > 0 && !generated[0].Vector.IsEmpty)
            {
                return generated[0].Vector.ToArray();
            }
        }

        return MatryoshkaSemanticProjection.Project(text, Dimensions);
    }
}
