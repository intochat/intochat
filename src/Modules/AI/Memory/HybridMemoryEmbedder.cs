using System.IO.Hashing;
using System.Text;
using DigitalBrain.Log;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Modules.AI.Memory;

internal interface IMemoryEmbedder
{
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);

    async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new float[texts.Count][];
        for (var i = 0; i < texts.Count; i++)
        {
            result[i] = await EmbedAsync(texts[i], ct).ConfigureAwait(false);
        }
        return result;
    }
}

internal sealed class HybridMemoryEmbedder(
    IEnumerable<ILocalRuntime>? runtimes = null,
    IServiceProvider? services = null,
    global::Microsoft.Extensions.Logging.ILogger<HybridMemoryEmbedder>? logger = null) : IMemoryEmbedder
{
    public const int LocalDimension = 384;
    private const int CloudBatchSize = 96;
    private static readonly TimeSpan LocalEmbedTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LocalBatchTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloudEmbedTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CloudBatchTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Embeds many texts with one provider call per 96 texts. With a configured embedding provider a failed batch throws
    /// (never silently mixing vector spaces); without one, tries local Ollama batch embedding and falls back cleanly to
    /// the deterministic local vector.
    /// </summary>
    public async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new float[texts.Count][];
        var catalogGenerator = services?.GetService(typeof(ModelCatalog)) is ModelCatalog catalog
            ? await TryCreateGeneratorAsync(catalog, ct).ConfigureAwait(false)
            : null;
        using var localGenerator = catalogGenerator is null
            ? await TryCreateRuntimeGeneratorAsync(ct).ConfigureAwait(false)
            : null;

        for (var start = 0; start < texts.Count; start += CloudBatchSize)
        {
            var count = Math.Min(CloudBatchSize, texts.Count - start);
            var batch = new string[count];
            for (var i = 0; i < count; i++)
            {
                batch[i] = string.IsNullOrWhiteSpace(texts[start + i]) ? " " : texts[start + i];
            }

            float[][] vectors;
            if (catalogGenerator is not null)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(CloudBatchTimeout);
                var generated = await catalogGenerator.GenerateAsync(batch, cancellationToken: cts.Token).ConfigureAwait(false);
                if (generated.Count != count || generated.Any(static g => g.Vector.Length == 0))
                {
                    throw new InvalidOperationException($"Embedding provider returned {generated.Count} vectors for {count} inputs.");
                }
                vectors = [.. generated.Select(static g => g.Vector.ToArray())];
            }
            else
            {
                vectors = localGenerator is not null
                    ? await TryGenerateLocalBatchAsync(localGenerator, batch, ct).ConfigureAwait(false) ?? [.. batch.Select(LocalDeterministicEmbed)]
                    : [.. batch.Select(LocalDeterministicEmbed)];
            }

            for (var i = 0; i < count; i++)
            {
                NormalizeInPlace(vectors[i]);
                result[start + i] = vectors[i];
            }
        }

        return result;
    }

    private async Task<global::Microsoft.Extensions.AI.IEmbeddingGenerator<string, global::Microsoft.Extensions.AI.Embedding<float>>?> TryCreateRuntimeGeneratorAsync(CancellationToken ct)
    {
        var ollama = runtimes?.FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        if (ollama is null)
        {
            return null;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalEmbedTimeout);

        try
        {
            await foreach (var card in ollama.Installed(cts.Token).ConfigureAwait(false))
            {
                if (card.Can.HasFlag(Abilities.Embed))
                {
                    return ollama.Embed(card.Id);
                }
            }

            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            (logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HybridMemoryEmbedder>.Instance)
                .LogSwallowed(error, "probing local Ollama runtime for batch embedding");
            return null;
        }
    }

    private async Task<float[][]?> TryGenerateLocalBatchAsync(
        global::Microsoft.Extensions.AI.IEmbeddingGenerator<string, global::Microsoft.Extensions.AI.Embedding<float>> generator,
        string[] batch,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalBatchTimeout);
        try
        {
            var generated = await generator.GenerateAsync(batch, cancellationToken: cts.Token).ConfigureAwait(false);
            if (generated.Count != batch.Length || generated.Any(static g => g.Vector.Length == 0))
            {
                return null;
            }

            return [.. generated.Select(static g => g.Vector.ToArray())];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            (logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HybridMemoryEmbedder>.Instance)
                .LogSwallowed(error, "batch-embedding memory texts through local Ollama runtime");
            return null;
        }
    }

    private async Task<global::Microsoft.Extensions.AI.IEmbeddingGenerator<string, global::Microsoft.Extensions.AI.Embedding<float>>?> TryCreateGeneratorAsync(ModelCatalog catalog, CancellationToken ct)
    {
        try
        {
            return await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            (logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HybridMemoryEmbedder>.Instance)
                .LogSwallowed(error, "creating ModelRole.Embed generator for batch embedding");
            return null;
        }
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[LocalDimension];
        }

        var semantic = await TryEmbedWithModelRoleAsync(text, ct).ConfigureAwait(false)
            ?? await TryEmbedWithRuntimeAsync(text, ct).ConfigureAwait(false);
        return semantic ?? LocalDeterministicEmbed(text);
    }

    private async Task<float[]?> TryEmbedWithModelRoleAsync(string text, CancellationToken ct)
    {
        if (services?.GetService(typeof(ModelCatalog)) is not ModelCatalog catalog)
        {
            return null;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CloudEmbedTimeout);

        try
        {
            var generator = await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, cts.Token).ConfigureAwait(false);
            if (generator is null)
            {
                return null;
            }

            var generated = await generator.GenerateAsync([text], cancellationToken: cts.Token).ConfigureAwait(false);
            if (generated.Count == 0 || generated[0].Vector.Length == 0)
            {
                return null;
            }

            var vector = generated[0].Vector.ToArray();
            NormalizeInPlace(vector);
            return vector;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            (logger ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HybridMemoryEmbedder>.Instance)
                .LogSwallowed(error, "embedding memory text through configured ModelRole.Embed provider");
            return null;
        }
    }

    private async Task<float[]?> TryEmbedWithRuntimeAsync(string text, CancellationToken ct)
    {
        var ollama = runtimes?.FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        if (ollama is null)
        {
            return null;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalEmbedTimeout);

        try
        {
            ModelCard? embedCard = null;
            await foreach (var card in ollama.Installed(cts.Token).ConfigureAwait(false))
            {
                if (card.Can.HasFlag(Abilities.Embed))
                {
                    embedCard = card;
                    break;
                }
            }

            if (embedCard is null)
            {
                return null;
            }

            using var generator = ollama.Embed(embedCard.Id);
            if (generator is null)
            {
                return null;
            }

            var generated = await generator.GenerateAsync([text], cancellationToken: cts.Token).ConfigureAwait(false);
            if (generated.Count == 0 || generated[0].Vector.Length == 0)
            {
                return null;
            }

            var vector = generated[0].Vector.ToArray();
            NormalizeInPlace(vector);
            return vector;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger<HybridMemoryEmbedder>.Instance.LogSwallowed(error, "embedding memory text through local Ollama runtime");
            return null;
        }
    }

    // Deterministic 384-dimensional feature-hashed word + character 3/4-gram embedding with L2 normalization.
    // Captures morphological and subword similarity ("deleting" <-> "delete", "repositories" <-> "repo")
    // in <0.1ms with zero external runtime dependencies.
    public static float[] LocalDeterministicEmbed(string text)
    {
        var vector = new float[LocalDimension];
        var normalized = text.ToLowerInvariant();
        var tokens = HybridMemoryScorer.Tokenize(normalized);

        foreach (var token in tokens)
        {
            AccumulateFeature(vector, "w:" + token, 2.0f);
            var stem = Stem(token);
            if (!string.Equals(stem, token, StringComparison.Ordinal))
            {
                AccumulateFeature(vector, "s:" + stem, 1.6f);
            }

            var padded = $"<{token}>";
            for (var n = 3; n <= 4; n++)
            {
                if (padded.Length < n) { continue; }
                for (var i = 0; i <= padded.Length - n; i++)
                {
                    AccumulateFeature(vector, padded.Substring(i, n), 0.75f);
                }
            }
        }

        NormalizeInPlace(vector);
        return vector;
    }

    private static string Stem(string word)
    {
        if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal)) { return word[..^3]; }
        if (word.Length > 5 && word.EndsWith("ies", StringComparison.Ordinal)) { return word[..^3] + "y"; }
        if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal)) { return word[..^2]; }
        if (word.Length > 4 && word.EndsWith("es", StringComparison.Ordinal)) { return word[..^2]; }
        if (word.Length > 3 && word.EndsWith("s", StringComparison.Ordinal)) { return word[..^1]; }
        return word;
    }

    private static void AccumulateFeature(float[] vector, string feature, float weight)
    {
        var bytes = Encoding.UTF8.GetBytes(feature);
        var hash = XxHash64.HashToUInt64(bytes);
        var index = (int)(hash % (ulong)vector.Length);
        var sign = ((hash >> 32) & 1UL) == 0 ? 1.0f : -1.0f;
        vector[index] += sign * weight;
    }

    internal static void NormalizeInPlace(float[] vector)
    {
        double sumSq = 0;
        for (var i = 0; i < vector.Length; i++)
        {
            sumSq += (double)vector[i] * vector[i];
        }
        if (sumSq <= 1e-12)
        {
            return;
        }
        var inv = (float)(1.0 / Math.Sqrt(sumSq));
        for (var i = 0; i < vector.Length; i++)
        {
            vector[i] *= inv;
        }
    }
}

internal static class HybridMemoryScorer
{
    public static string[] Tokenize(string text)
        => text.Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']', '{', '}', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static w => w.Length >= 2)
            .Select(static w => w.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public static double Cosine(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        double dot = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
        }
        return Math.Clamp(dot, 0.0, 1.0);
    }

    public static double CosineSimilarity(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom <= 1e-12 ? 0.0 : dot / denom;
    }

    public static double LexicalScore(string document, string[] queryTerms)
    {
        if (queryTerms.Length == 0 || string.IsNullOrWhiteSpace(document))
        {
            return 0;
        }

        var matched = 0;
        foreach (var term in queryTerms)
        {
            if (document.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                matched++;
            }
        }
        return (double)matched / queryTerms.Length;
    }

    public static bool ScopeMatches(string noteScope, string? activeScope)
    {
        if (string.IsNullOrWhiteSpace(noteScope))
        {
            return true;
        }
        if (string.Equals(noteScope, "owner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(noteScope, "global", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return !string.IsNullOrWhiteSpace(activeScope)
            && string.Equals(noteScope, activeScope.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
