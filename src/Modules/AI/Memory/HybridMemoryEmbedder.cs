using System.IO.Hashing;
using System.Numerics.Tensors;
using System.Text;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

internal interface IMemoryEmbedder
{
    Task<float[]> EmbedAsync(string text, CancellationToken ct = default);

    async Task<IReadOnlyList<(string ModelId, float[] Vector, float Weight)>> EmbedParallelCompassesAsync(string text, CancellationToken ct = default)
    {
        var single = await EmbedAsync(text, ct).ConfigureAwait(false);
        return [("default-compass", single, 1.0f)];
    }

    async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new float[texts.Count][];
        for (var i = 0; i < texts.Count; i++) { result[i] = await EmbedAsync(texts[i], ct).ConfigureAwait(false); }
        return result;
    }
}

internal sealed partial class HybridMemoryEmbedder(
    IEnumerable<ILocalRuntime>? runtimes = null,
    IServiceProvider? services = null,
    ILogger<HybridMemoryEmbedder>? logger = null) : IMemoryEmbedder
{
    public const int LocalDimension = 384;
    private const int CloudBatchSize = 96;
    private static readonly TimeSpan LocalEmbedTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LocalBatchTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan CloudEmbedTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CloudBatchTimeout = TimeSpan.FromSeconds(30);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<HybridMemoryEmbedder>.Instance;

    public async Task<float[][]> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        var result = new float[texts.Count][];
        var catalogGenerator = services?.GetService(typeof(ModelCatalog)) is ModelCatalog catalog
            ? await TryCreateGeneratorAsync(catalog, ct).ConfigureAwait(false)
            : null;
        using var localGenerator = catalogGenerator is null ? await TryCreateRuntimeGeneratorAsync(ct).ConfigureAwait(false) : null;

        for (var start = 0; start < texts.Count; start += CloudBatchSize)
        {
            var count = Math.Min(CloudBatchSize, texts.Count - start);
            var batch = new string[count];
            for (var i = 0; i < count; i++) { batch[i] = string.IsNullOrWhiteSpace(texts[start + i]) ? " " : texts[start + i]; }

            var vectors = await EmbedBatchSliceAsync(catalogGenerator, localGenerator, batch, ct).ConfigureAwait(false);
            for (var i = 0; i < count; i++) { NormalizeInPlace(vectors[i]); result[start + i] = vectors[i]; }
        }

        return result;
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) { return new float[LocalDimension]; }

        var compasses = await EmbedParallelCompassesAsync(text, ct).ConfigureAwait(false);
        if (compasses.Count == 0) { return LocalDeterministicEmbed(text); }
        if (compasses.Count == 1 && compasses[0].Vector.Length == LocalDimension) { return compasses[0].Vector; }

        var aligner = services?.GetService(typeof(ProcrustesCompassAligner)) as ProcrustesCompassAligner
            ?? new ProcrustesCompassAligner(LocalDimension);
        return aligner.ComputeAlignedCentroid([.. compasses.Select(static c => ((string?)c.ModelId, c.Vector, c.Weight))]);
    }

    public async Task<IReadOnlyList<(string ModelId, float[] Vector, float Weight)>> EmbedParallelCompassesAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) { return [("local-deterministic", new float[LocalDimension], 1.0f)]; }

        var aligner = services?.GetService(typeof(ProcrustesCompassAligner)) as ProcrustesCompassAligner;
        var tasks = new List<Task<(string ModelId, float[]? Vector, float Weight)>>(4) { TryEmbedNamedWithModelRoleAsync(text, aligner, ct) };
        foreach (var rt in runtimes ?? []) { tasks.Add(TryEmbedAllRuntimeCardsAsync(rt, text, aligner, ct)); }

        var completed = await Task.WhenAll(tasks).ConfigureAwait(false);
        return CollectCompassResults(text, completed);
    }

    public static float[] LocalDeterministicEmbed(string text)
    {
        var vector = new float[LocalDimension];
        foreach (var token in HybridMemoryScorer.Tokenize(text.ToLowerInvariant()))
        {
            AccumulateFeature(vector, "w:" + token, 2.0f);
            var stem = Stem(token);
            if (!string.Equals(stem, token, StringComparison.Ordinal)) { AccumulateFeature(vector, "s:" + stem, 1.6f); }

            var padded = $"<{token}>";
            for (var n = 3; n <= 4 && padded.Length >= n; n++)
            {
                for (var i = 0; i <= padded.Length - n; i++) { AccumulateFeature(vector, padded.Substring(i, n), 0.75f); }
            }
        }

        NormalizeInPlace(vector);
        return vector;
    }

    internal static void NormalizeInPlace(float[] vector)
    {
        var norm = TensorPrimitives.Norm(vector);
        if (norm <= 1e-6f) { return; }
        TensorPrimitives.Divide(vector, norm, vector);
    }

    private async Task<float[][]> EmbedBatchSliceAsync(
        IEmbeddingGenerator<string, Embedding<float>>? catalogGenerator,
        IEmbeddingGenerator<string, Embedding<float>>? localGenerator,
        string[] batch,
        CancellationToken ct)
    {
        if (catalogGenerator is not null)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(CloudBatchTimeout);
            var generated = await catalogGenerator.GenerateAsync(batch, cancellationToken: cts.Token).ConfigureAwait(false);
            if (generated.Count != batch.Length || generated.Any(static g => g.Vector.Length == 0))
            {
                throw new InvalidOperationException($"Embedding provider returned {generated.Count} vectors for {batch.Length} inputs.");
            }

            return [.. generated.Select(static g => g.Vector.ToArray())];
        }

        return localGenerator is not null
            ? await TryGenerateLocalBatchAsync(localGenerator, batch, ct).ConfigureAwait(false) ?? [.. batch.Select(LocalDeterministicEmbed)]
            : [.. batch.Select(LocalDeterministicEmbed)];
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
        var hash = XxHash64.HashToUInt64(Encoding.UTF8.GetBytes(feature));
        var index = (int)(hash % (ulong)vector.Length);
        var sign = ((hash >> 32) & 1UL) == 0 ? 1.0f : -1.0f;
        vector[index] += sign * weight;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing local Ollama runtime for batch embedding")]
    private static partial void Warn_probing_local_Ollama_runtime_for_bat(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "batch-embedding memory texts through local Ollama runtime")]
    private static partial void Warn_batch_embedding_memory_texts_through(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "creating ModelRole.Embed generator for batch embedding")]
    private static partial void Warn_creating_ModelRole_Embed_generator_f(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "probing local runtime for multi-compass embedding")]
    private static partial void Warn_probing_local_runtime_for_multi_comp(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "calibrating Procrustes anchor basis for embedding compass")]
    private static partial void Warn_calibrating_Procrustes_anchor_basis_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "embedding memory text through configured ModelRole.Embed provider")]
    private static partial void Warn_embedding_memory_text_through_config(ILogger logger, Exception exception);
}
