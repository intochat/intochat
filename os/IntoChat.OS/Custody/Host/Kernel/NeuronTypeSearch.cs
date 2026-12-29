using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Kernel;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Host.Kernel;

public sealed class NeuronTypeSearch(
    IBrainObserver kernel,
    IEnumerable<IRuntimeCapabilitySource> live,
    IEmbeddingGenerator<string, Embedding<float>>? embeddings,
    ILogger<NeuronTypeSearch>? logger = null,
    IntoChat.Sdk.Identity.Access.ICallerAmbient? callers = null) : INeuronContractSearch, IDisposable
{
    private const int MaxTake = 100;
    internal const int MaxCapabilitySourceConcurrency = 8;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, float[]> _vectors = new(StringComparer.Ordinal);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<NeuronTypeSearch>.Instance;

    public static NeuronTypeSearch Create(IServiceProvider services) => new(
        services.GetRequiredService<IBrainObserver>(), services.GetServices<IRuntimeCapabilitySource>(), Embeddings(services),
        services.GetService<ILogger<NeuronTypeSearch>>(), services.GetService<IntoChat.Sdk.Identity.Access.ICallerAmbient>());

    public async Task<IReadOnlyList<NeuronType>> Capabilities(CancellationToken ct)
    {
        List<NeuronType> entries = [.. (await kernel.Types(ct).ConfigureAwait(false)).Where(static type => type.Kind == TypeKind.Neuron).Select(FromBrainType)];
        if (callers?.Current is not { } caller) { return entries; }
        var brain = caller.Brain.Value;
        var sources = live as IReadOnlyList<IRuntimeCapabilitySource> ?? [.. live];
        if (sources.Count == 1)
        {
            var single = await ReadCapabilitySourceAsync(sources[0], brain, gate: null, ct).ConfigureAwait(false);
            if (single is not null) { entries.AddRange(single); }
            return entries;
        }

        if (sources.Count > 1)
        {
            using var gate = new SemaphoreSlim(MaxCapabilitySourceConcurrency, MaxCapabilitySourceConcurrency);
            var tasks = new Task<IReadOnlyList<NeuronType>?>[sources.Count];
            for (var i = 0; i < sources.Count; i++)
            {
                tasks[i] = ReadCapabilitySourceAsync(sources[i], brain, gate, ct);
            }

            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            for (var i = 0; i < results.Length; i++)
            {
                if (results[i] is { } items) { entries.AddRange(items); }
            }
        }

        return entries;
    }

    private async Task<IReadOnlyList<NeuronType>?> ReadCapabilitySourceAsync(
        IRuntimeCapabilitySource source,
        string brain,
        SemaphoreSlim? gate,
        CancellationToken ct)
    {
        if (gate is not null) { await gate.WaitAsync(ct).ConfigureAwait(false); }
        try
        {
            return await source.Read(brain, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(error, "Capability source {Source} failed for brain {Brain}", source.GetType().Name, brain);
            return null;
        }
        finally
        {
            gate?.Release();
        }
    }

    public async Task<IReadOnlyList<NeuronTypeHit>> Search(string query, int take = 10, CancellationToken ct = default)
        => await Search(query, await Capabilities(ct).ConfigureAwait(false), take, ct).ConfigureAwait(false);

    Task<IReadOnlyList<NeuronTypeHit>> INeuronContractSearch.Search(string query, IReadOnlyList<NeuronType> entries, int take, CancellationToken ct)
        => Search(query, entries, take, ct, queryVector: null);

    public async Task<IReadOnlyList<NeuronTypeHit>> Search(string query, IReadOnlyList<NeuronType> entries, int take = 10, CancellationToken ct = default,
        float[]? queryVector = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 1);
        ct.ThrowIfCancellationRequested();
        take = Math.Min(take, MaxTake);
        if (embeddings is null) { return ByWords(entries, query, take); }
        if (entries.Count == 0) { return []; }
        try
        {
            var vectors = await Vectors(entries, ct).ConfigureAwait(false);
            queryVector ??= (await embeddings.GenerateAsync([query], cancellationToken: ct).ConfigureAwait(false))[0].Vector.ToArray();
            if (queryVector.Length != vectors[0].Length)
            { throw new InvalidOperationException("The embedding provider returned a query vector of a different size than the type vectors."); }
            return [.. entries.Select((type, index) => new NeuronTypeHit(type, Cosine(queryVector, vectors[index])))
                .OrderByDescending(static hit => hit.Score).ThenBy(static hit => hit.Type.Id, StringComparer.Ordinal).Take(take)];
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.LogWarning(error, "Embedding search failed; falling back to lexical search.");
            return ByWords(entries, query, take);
        }
    }

    public void Dispose() => _gate.Dispose();

    private static NeuronType FromBrainType(BrainType entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var name = entry.Name[(entry.Name.LastIndexOf('.') + 1)..];
        return new(entry.Alias, entry.Origin, name.StartsWith('I') ? name[1..] : name, entry.Description, entry.Shape, entry.Name);
    }

    private static IEmbeddingGenerator<string, Embedding<float>>? Embeddings(IServiceProvider services)
    {
        try { return services.GetService<IEmbeddingGenerator<string, Embedding<float>>>(); }
        catch (InvalidOperationException) { return null; }
    }

    private async Task<float[][]> Vectors(IReadOnlyList<NeuronType> entries, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var missing = entries.Where(entry => !_vectors.ContainsKey(Key(entry))).ToArray();
            if (missing.Length > 0)
            {
                var generated = await embeddings!.GenerateAsync(missing.Select(Text), cancellationToken: ct).ConfigureAwait(false);
                var vectors = generated.Select(static embedding => embedding.Vector.ToArray()).ToArray();
                if (vectors.Length != missing.Length || vectors[0].Length == 0 || vectors.Any(vector => vector.Length != vectors[0].Length))
                { throw new InvalidOperationException("The embedding provider returned an invalid set of type vectors."); }
                for (var i = 0; i < missing.Length; i++) { _vectors[Key(missing[i])] = vectors[i]; }
            }
            return [.. entries.Select(entry => _vectors[Key(entry)])];
        }
        finally { _ = _gate.Release(); }
    }

    private static string Key(NeuronType entry) => entry.Id + "\n" + Text(entry);

    private static string Text(NeuronType entry) => entry.Name + ": " + entry.Description + "\n" + string.Join('\n', entry.Methods);

    private static NeuronTypeHit[] ByWords(IReadOnlyList<NeuronType> entries, string query, int take)
    {
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [.. entries.Select(type => new NeuronTypeHit(type, terms.Count(term =>
                (type.Id + " " + type.Name + " " + type.Description + " " + string.Join(" ", type.Methods)).Contains(term, StringComparison.OrdinalIgnoreCase))))
            .Where(static hit => hit.Score > 0).OrderByDescending(static hit => hit.Score).ThenBy(static hit => hit.Type.Id, StringComparer.Ordinal).Take(take)];
    }

    private static double Cosine(float[] left, float[] right)
    {
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += left[i] * right[i];
            leftNorm += left[i] * left[i];
            rightNorm += right[i] * right[i];
        }
        return leftNorm == 0 || rightNorm == 0 ? 0 : dot / Math.Sqrt(leftNorm * rightNorm);
    }
}
