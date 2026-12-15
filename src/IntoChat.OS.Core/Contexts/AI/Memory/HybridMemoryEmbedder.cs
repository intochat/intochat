using System.IO.Hashing;
using System.Text;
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
        for (var i = 0; i < texts.Count; i++)
        {
            result[i] = await EmbedAsync(texts[i], ct).ConfigureAwait(false);
        }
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

    private async Task<IEmbeddingGenerator<string, Embedding<float>>?> TryCreateRuntimeGeneratorAsync(CancellationToken ct)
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
            Warn_probing_local_Ollama_runtime_for_bat(_logger, error);
            return null;
        }
    }

    private async Task<float[][]?> TryGenerateLocalBatchAsync(
        IEmbeddingGenerator<string, Embedding<float>> generator,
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
            Warn_batch_embedding_memory_texts_through(_logger, error);
            return null;
        }
    }

    private async Task<IEmbeddingGenerator<string, Embedding<float>>?> TryCreateGeneratorAsync(ModelCatalog catalog, CancellationToken ct)
    {
        try
        {
            return await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_creating_ModelRole_Embed_generator_f(_logger, error);
            return null;
        }
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new float[LocalDimension];
        }

        var compasses = await EmbedParallelCompassesAsync(text, ct).ConfigureAwait(false);
        if (compasses.Count == 0)
        {
            return LocalDeterministicEmbed(text);
        }

        if (compasses.Count == 1 && compasses[0].Vector.Length == LocalDimension)
        {
            return compasses[0].Vector;
        }

        var aligner = services?.GetService(typeof(DigitalBrain.Graph.ProcrustesCompassAligner)) as DigitalBrain.Graph.ProcrustesCompassAligner
            ?? new DigitalBrain.Graph.ProcrustesCompassAligner(LocalDimension);
        return aligner.ComputeAlignedCentroid(
            [.. compasses.Select(static c => ((string?)c.ModelId, c.Vector, c.Weight))]);
    }

    public async Task<IReadOnlyList<(string ModelId, float[] Vector, float Weight)>> EmbedParallelCompassesAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [("local-deterministic", new float[LocalDimension], 1.0f)];
        }

        var aligner = services?.GetService(typeof(DigitalBrain.Graph.ProcrustesCompassAligner)) as DigitalBrain.Graph.ProcrustesCompassAligner;
        var tasks = new List<Task<(string ModelId, float[]? Vector, float Weight)>>(4);

        var roleTask = TryEmbedNamedWithModelRoleAsync(text, aligner, ct);
        tasks.Add(roleTask);

        if (runtimes is not null)
        {
            foreach (var rt in runtimes)
            {
                tasks.Add(TryEmbedAllRuntimeCardsAsync(rt, text, aligner, ct));
            }
        }

        var deterministicVec = LocalDeterministicEmbed(text);
        var structuralVec = (text.Contains('{', StringComparison.Ordinal) || text.Contains(';', StringComparison.Ordinal) || text.Contains('(', StringComparison.Ordinal))
            ? DigitalBrain.Graph.SpectralLaplacianBasis.DecomposeStructuralTree(text).CanonicalSpectralEmbedding
            : null;

        var completed = await Task.WhenAll(tasks).ConfigureAwait(false);
        var results = new List<(string ModelId, float[] Vector, float Weight)>(completed.Length + 2);
        var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (modelId, vec, weight) in completed)
        {
            if (vec is { Length: > 0 } && seenModels.Add(modelId))
            {
                results.Add((modelId, vec, weight));
            }
        }

        // Always fuse deterministic subword/stem compass (and structural Laplacian basis for code/JSON)
        // so exact technical identifiers + neural semantic paraphrases reinforce simultaneously
        var detWeight = results.Count > 0 ? 0.35f : 1.0f;
        results.Add(("local-deterministic", deterministicVec, detWeight));
        if (structuralVec is { Length: > 0 })
        {
            results.Add(("laplacian-structural", structuralVec, 0.25f));
        }

        return results;
    }

    private async Task<(string ModelId, float[]? Vector, float Weight)> TryEmbedNamedWithModelRoleAsync(
        string text,
        DigitalBrain.Graph.ProcrustesCompassAligner? aligner,
        CancellationToken ct)
    {
        var vec = await TryEmbedWithModelRoleAsync(text, ct).ConfigureAwait(false);
        if (vec is { Length: > 0 } && aligner is not null && vec.Length != aligner.TargetDimensions && !aligner.IsCalibrated("model-role-embed"))
        {
            await TryAutoCalibrateGeneratorAsync("model-role-embed", async batch =>
            {
                if (services?.GetService(typeof(ModelCatalog)) is not ModelCatalog catalog) { return null; }
                var gen = await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, ct).ConfigureAwait(false);
                if (gen is null) { return null; }
                var res = await gen.GenerateAsync(batch, cancellationToken: ct).ConfigureAwait(false);
                return [.. res.Select(static r => r.Vector.ToArray())];
            }, aligner).ConfigureAwait(false);
        }

        return ("model-role-embed", vec, 1.0f);
    }

    private async Task<(string ModelId, float[]? Vector, float Weight)> TryEmbedAllRuntimeCardsAsync(
        ILocalRuntime runtime,
        string text,
        DigitalBrain.Graph.ProcrustesCompassAligner? aligner,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalEmbedTimeout);
        try
        {
            await foreach (var card in runtime.Installed(cts.Token).ConfigureAwait(false))
            {
                if (!card.Can.HasFlag(Abilities.Embed))
                {
                    continue;
                }

                using var generator = runtime.Embed(card.Id);
                if (generator is null)
                {
                    continue;
                }

                var modelKey = $"{runtime.Id}:{card.Id.Value}";
                var generated = await generator.GenerateAsync([text], cancellationToken: cts.Token).ConfigureAwait(false);
                if (generated.Count > 0 && generated[0].Vector.Length > 0)
                {
                    var vec = generated[0].Vector.ToArray();
                    NormalizeInPlace(vec);
                    if (aligner is not null && vec.Length != aligner.TargetDimensions && !aligner.IsCalibrated(modelKey))
                    {
                        var capturedGen = generator;
                        await TryAutoCalibrateGeneratorAsync(modelKey, async batch =>
                        {
                            var anchorGen = await capturedGen.GenerateAsync(batch, cancellationToken: cts.Token).ConfigureAwait(false);
                            return [.. anchorGen.Select(static r => r.Vector.ToArray())];
                        }, aligner).ConfigureAwait(false);
                    }

                    return (modelKey, vec, 1.0f);
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_probing_local_runtime_for_multi_comp(_logger, error);
        }

        return ($"{runtime.Id}:none", null, 0f);
    }

    private async Task TryAutoCalibrateGeneratorAsync(
        string modelKey,
        Func<IReadOnlyList<string>, Task<float[][]?>> batchEmbed,
        DigitalBrain.Graph.ProcrustesCompassAligner aligner)
    {
        try
        {
            var anchors = DigitalBrain.Graph.ProcrustesCompassAligner.DefaultAnchorCorpus;
            var encAnchors = await batchEmbed(anchors).ConfigureAwait(false);
            if (encAnchors is null || encAnchors.Length != anchors.Count)
            {
                return;
            }

            var refAnchors = anchors.Select(LocalDeterministicEmbed).ToArray();
            aligner.CalibrateEncoder(modelKey, encAnchors, refAnchors);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_calibrating_Procrustes_anchor_basis_(_logger, error);
        }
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
            Warn_embedding_memory_text_through_config(_logger, error);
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
            Warn_embedding_memory_text_through_local_(_logger, error);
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
    [LoggerMessage(Level = LogLevel.Warning, Message = "embedding memory text through local Ollama runtime")]
    private static partial void Warn_embedding_memory_text_through_local_(ILogger logger, Exception exception);

}

internal static partial class HybridMemoryScorer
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
