using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed partial class HybridMemoryEmbedder
{
    private static List<(string ModelId, float[] Vector, float Weight)> CollectCompassResults(
        string text, (string ModelId, float[]? Vector, float Weight)[] completed)
    {
        var results = new List<(string ModelId, float[] Vector, float Weight)>(completed.Length + 2);
        var seenModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (modelId, vec, weight) in completed)
        {
            if (vec is { Length: > 0 } && seenModels.Add(modelId)) { results.Add((modelId, vec, weight)); }
        }

        results.Add(("local-deterministic", LocalDeterministicEmbed(text), results.Count > 0 ? 0.35f : 1.0f));
        if (text.Contains('{', StringComparison.Ordinal) || text.Contains(';', StringComparison.Ordinal) || text.Contains('(', StringComparison.Ordinal))
        {
            var structuralVec = SpectralLaplacianBasis.DecomposeStructuralTree(text).CanonicalSpectralEmbedding;
            if (structuralVec is { Length: > 0 }) { results.Add(("laplacian-structural", structuralVec, 0.25f)); }
        }

        return results;
    }

    private async Task<IEmbeddingGenerator<string, Embedding<float>>?> TryCreateRuntimeGeneratorAsync(CancellationToken ct)
    {
        var ollama = runtimes?.FirstOrDefault(static r => r.Id == RuntimeId.Ollama);
        if (ollama is null) { return null; }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalEmbedTimeout);
        try
        {
            await foreach (var card in ollama.Installed(cts.Token).ConfigureAwait(false))
            {
                if (card.Can.HasFlag(Abilities.Embed)) { return ollama.Embed(card.Id); }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { _logger.LogDebug("Timed out probing Ollama for embeddings."); }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_probing_local_Ollama_runtime_for_bat(_logger, error); }
        return null;
    }

    private async Task<float[][]?> TryGenerateLocalBatchAsync(IEmbeddingGenerator<string, Embedding<float>> generator, string[] batch, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalBatchTimeout);
        try
        {
            var generated = await generator.GenerateAsync(batch, cancellationToken: cts.Token).ConfigureAwait(false);
            return generated.Count == batch.Length && !generated.Any(static g => g.Vector.Length == 0)
                ? [.. generated.Select(static g => g.Vector.ToArray())]
                : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_batch_embedding_memory_texts_through(_logger, error); return null; }
    }

    private async Task<IEmbeddingGenerator<string, Embedding<float>>?> TryCreateGeneratorAsync(ModelCatalog catalog, CancellationToken ct)
    {
        try { return await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_creating_ModelRole_Embed_generator_f(_logger, error); return null; }
    }

    private async Task<(string ModelId, float[]? Vector, float Weight)> TryEmbedNamedWithModelRoleAsync(string text, ProcrustesCompassAligner? aligner, CancellationToken ct)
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

    private async Task<(string ModelId, float[]? Vector, float Weight)> TryEmbedAllRuntimeCardsAsync(ILocalRuntime runtime, string text, ProcrustesCompassAligner? aligner, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(LocalEmbedTimeout);
        try
        {
            await foreach (var card in runtime.Installed(cts.Token).ConfigureAwait(false))
            {
                if (!card.Can.HasFlag(Abilities.Embed)) { continue; }
                using var generator = runtime.Embed(card.Id);
                if (generator is null) { continue; }

                var modelKey = $"{runtime.Id}:{card.Id.Value}";
                var generated = await generator.GenerateAsync([text], cancellationToken: cts.Token).ConfigureAwait(false);
                if (generated.Count == 0 || generated[0].Vector.Length == 0) { continue; }

                var vec = generated[0].Vector.ToArray();
                NormalizeInPlace(vec);
                await MaybeCalibrateLocalCardAsync(modelKey, vec, generator, aligner, cts.Token).ConfigureAwait(false);
                return (modelKey, vec, 1.0f);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { _logger.LogDebug("Timed out probing runtime {RuntimeId} for compass.", runtime.Id); }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_probing_local_runtime_for_multi_comp(_logger, error); }
        return ($"{runtime.Id}:none", null, 0f);
    }

    private async Task MaybeCalibrateLocalCardAsync(
        string modelKey, float[] vec, IEmbeddingGenerator<string, Embedding<float>> generator, ProcrustesCompassAligner? aligner, CancellationToken ct)
    {
        if (aligner is null || vec.Length == aligner.TargetDimensions || aligner.IsCalibrated(modelKey)) { return; }
        await TryAutoCalibrateGeneratorAsync(modelKey, async batch =>
        {
            var anchorGen = await generator.GenerateAsync(batch, cancellationToken: ct).ConfigureAwait(false);
            return [.. anchorGen.Select(static r => r.Vector.ToArray())];
        }, aligner).ConfigureAwait(false);
    }

    private async Task TryAutoCalibrateGeneratorAsync(string modelKey, Func<IReadOnlyList<string>, Task<float[][]?>> batchEmbed, ProcrustesCompassAligner aligner)
    {
        try
        {
            var anchors = ProcrustesCompassAligner.DefaultAnchorCorpus;
            var encAnchors = await batchEmbed(anchors).ConfigureAwait(false);
            if (encAnchors is null || encAnchors.Length != anchors.Count) { return; }
            aligner.CalibrateEncoder(modelKey, encAnchors, anchors.Select(LocalDeterministicEmbed).ToArray());
        }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_calibrating_Procrustes_anchor_basis_(_logger, error); }
    }

    private async Task<float[]?> TryEmbedWithModelRoleAsync(string text, CancellationToken ct)
    {
        if (services?.GetService(typeof(ModelCatalog)) is not ModelCatalog catalog) { return null; }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CloudEmbedTimeout);
        try
        {
            var generator = await catalog.TryCreateEmbeddingGeneratorAsync(brainId: null, cts.Token).ConfigureAwait(false);
            if (generator is null) { return null; }
            var generated = await generator.GenerateAsync([text], cancellationToken: cts.Token).ConfigureAwait(false);
            if (generated.Count == 0 || generated[0].Vector.Length == 0) { return null; }
            var vector = generated[0].Vector.ToArray();
            NormalizeInPlace(vector);
            return vector;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (Exception error) when (error is not OperationCanceledException) { Warn_embedding_memory_text_through_config(_logger, error); return null; }
    }
}
