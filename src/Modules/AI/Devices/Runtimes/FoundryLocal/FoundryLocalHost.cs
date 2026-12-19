using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Devices.Runtimes.FoundryLocal;

internal sealed partial record FoundryCatalogModel(
    string Id,
    string? Alias,
    string? Task,
    long? FileSizeBytes,
    bool SupportsToolCalling,
    bool HasNpuVariant,
    string? ExecutionProvider);

internal interface IFoundryLocalApi
{
    Task CreateManagerAsync(string? cacheDirectory, CancellationToken ct);
    Task<IReadOnlyList<FoundryCatalogModel>> ListCatalogAsync(CancellationToken ct);
    Task<IReadOnlyList<FoundryCatalogModel>> ListCachedAsync(CancellationToken ct);
    Task<IReadOnlyList<ModelId>> ListLoadedAsync(CancellationToken ct);
    Task DownloadAsync(string modelId, Action<float> onProgress, CancellationToken ct);
    Task LoadAsync(string modelId, CancellationToken ct);
    Task RemoveAsync(string modelId, CancellationToken ct);
    Task<Uri> StartWebServiceAsync(CancellationToken ct);
    Task<string> TranscribeFileAsync(string modelId, string audioFilePath, CancellationToken ct);
    Task UnloadAsync(string modelId, CancellationToken ct);
}

internal sealed partial class FoundryLocalHost(
    IFoundryLocalApi api,
    IOptionsMonitor<DevicesOptions> options,
    TimeProvider? clock = null) : IDisposable
{
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private readonly SemaphoreSlim _webGate = new(1, 1);
    private readonly TtlProbeCache<IReadOnlyList<FoundryCatalogModel>> _catalogCache = new(clock ?? TimeProvider.System, TimeSpan.FromSeconds(5));
    private bool _managerCreated;
    private Uri? _webServiceEndpoint;

    internal Uri? WebServiceEndpoint => Volatile.Read(ref _webServiceEndpoint);

    internal async Task Manager(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _managerCreated)) { return; }

        await _initGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_managerCreated) { return; }
            var cacheDir = options.CurrentValue.FoundryLocal.CacheDirectory;
            await api.CreateManagerAsync(string.IsNullOrWhiteSpace(cacheDir) ? null : cacheDir.Trim(), ct).ConfigureAwait(false);
            Volatile.Write(ref _managerCreated, true);
        }
        finally
        {
            _initGate.Release();
        }
    }

    internal async Task<IReadOnlyList<FoundryCatalogModel>> ListCatalogAsync(CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        return await _catalogCache.GetOrCreateAsync("catalog", api.ListCatalogAsync, ct).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<FoundryCatalogModel>> ListCachedAsync(CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        return await api.ListCachedAsync(ct).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<ModelId>> ListLoadedAsync(CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        return await api.ListLoadedAsync(ct).ConfigureAwait(false);
    }

    internal async Task DownloadAsync(string modelId, Action<float> onProgress, CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        await api.DownloadAsync(modelId, onProgress, ct).ConfigureAwait(false);
        _catalogCache.Invalidate();
    }

    internal async Task LoadAsync(string modelId, CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        await api.LoadAsync(modelId, ct).ConfigureAwait(false);
    }

    internal async Task RemoveAsync(string modelId, CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        await api.RemoveAsync(modelId, ct).ConfigureAwait(false);
        _catalogCache.Invalidate();
    }

    internal async Task<Uri> EnsureWebServiceAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _webServiceEndpoint) is { } ready) { return ready; }

        await Manager(ct).ConfigureAwait(false);
        await _webGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_webServiceEndpoint is { } existing) { return existing; }
            var uri = await api.StartWebServiceAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _webServiceEndpoint, uri);
            return uri;
        }
        finally
        {
            _webGate.Release();
        }
    }

    internal async Task<string> TranscribeFileAsync(string modelId, string audioFilePath, CancellationToken ct)
    {
        await Manager(ct).ConfigureAwait(false);
        return await api.TranscribeFileAsync(modelId, audioFilePath, ct).ConfigureAwait(false);
    }

    internal async Task UnloadAsync(string modelId, CancellationToken ct)
    {
        if (!Volatile.Read(ref _managerCreated)) { return; }
        await api.UnloadAsync(modelId, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _catalogCache.Dispose();
        _initGate.Dispose();
        _webGate.Dispose();
    }
}
