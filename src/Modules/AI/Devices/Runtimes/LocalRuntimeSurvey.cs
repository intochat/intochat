using DigitalBrain.Log;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Devices;

// What one local runtime answered: its probe, and the models it has installed (none when it was unreachable).
internal sealed record RuntimeReading(ILocalRuntime Runtime, RuntimeStatus Probe, ModelCard[] Installed);

/// <summary>
/// The one way this machine's <see cref="ILocalRuntime"/> instances are ordered, probed and listed. Runtimes are read
/// in precedence order (Ollama, Foundry Local, then the rest by id), so the first runtime that offers a model owns it.
/// A runtime that throws reads as unreachable or empty; only the caller's own cancellation propagates.
/// </summary>
internal static class LocalRuntimeSurvey
{
    internal static ILocalRuntime[] Order(IEnumerable<ILocalRuntime>? runtimes)
        => [.. (runtimes ?? [])
            .OrderBy(static r => r.Id == RuntimeId.Ollama ? 0 : r.Id == RuntimeId.FoundryLocal ? 1 : r.Id == RuntimeId.LlamaCpp ? 2 : 3)
            .ThenBy(static r => r.Id.Value, StringComparer.Ordinal)];

    // Probes every runtime concurrently and lists the installed models of each reachable one, in precedence order.
    internal static async Task<RuntimeReading[]> ReadAsync(IReadOnlyList<ILocalRuntime> ordered, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ordered);
        return ordered.Count == 0
            ? []
            : await Task.WhenAll(ordered.Select(runtime => ReadOneAsync(runtime, ct))).ConfigureAwait(false);
    }

    internal static async Task<RuntimeStatus> ProbeAsync(ILocalRuntime runtime, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        try
        {
            return await runtime.Probe(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (!IsCallerCancellation(error, ct))
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance.LogSwallowed(error, $"probing local runtime '{runtime.Id.Value}'");
            return new RuntimeStatus(runtime.Id, Reachable: false, Version: null, Endpoint: null);
        }
    }

    internal static Task<ModelCard[]> InstalledAsync(ILocalRuntime runtime, CancellationToken ct)
        => ListAsync(runtime, runtime.Installed, "installed", ct);

    internal static Task<ModelCard[]> CatalogAsync(ILocalRuntime runtime, CancellationToken ct)
        => ListAsync(runtime, runtime.Catalog, "catalog", ct);

    internal static async Task<HashSet<ModelId>> LoadedAsync(ILocalRuntime runtime, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        try
        {
            return [.. await runtime.Loaded(ct).ConfigureAwait(false)];
        }
        catch (Exception error) when (!IsCallerCancellation(error, ct))
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance.LogSwallowed(error, $"reading loaded models from runtime '{runtime.Id.Value}'");
            return [];
        }
    }

    private static async Task<RuntimeReading> ReadOneAsync(ILocalRuntime runtime, CancellationToken ct)
    {
        var probe = await ProbeAsync(runtime, ct).ConfigureAwait(false);
        var installed = probe.Reachable ? await InstalledAsync(runtime, ct).ConfigureAwait(false) : [];
        return new RuntimeReading(runtime, probe, installed);
    }

    private static async Task<ModelCard[]> ListAsync(
        ILocalRuntime runtime,
        Func<CancellationToken, IAsyncEnumerable<ModelCard>> source,
        string kind,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        var list = new List<ModelCard>();
        try
        {
            await foreach (var card in source(ct).ConfigureAwait(false))
            {
                list.Add(card);
            }
        }
        catch (Exception error) when (!IsCallerCancellation(error, ct))
        {
            global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance.LogSwallowed(error, $"listing {kind} models on runtime '{runtime.Id.Value}'");
        }
        return [.. list];
    }

    private static bool IsCallerCancellation(Exception error, CancellationToken ct)
        => error is OperationCanceledException && ct.IsCancellationRequested;
}
