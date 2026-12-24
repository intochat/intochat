using System.Collections.Concurrent;
using IntoChat.Modules.AI.Models;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Runtimes.FoundryLocal;

internal sealed partial class SdkFoundryLocalApi(ILogger<SdkFoundryLocalApi> logger) : IFoundryLocalApi
{
    private const long MiB = 1024L * 1024L;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, FoundryLocalAudioModel> _audioModels = new(StringComparer.OrdinalIgnoreCase);

    public async Task CreateManagerAsync(string? cacheDirectory, CancellationToken ct)
    {
        try
        {
            _ = FoundryLocalManager.Instance;
        }
        catch (FoundryLocalException)
        {
            var config = new global::Microsoft.AI.Foundry.Local.Configuration
            {
                AppName = "intochat-os",
                ModelCacheDir = cacheDirectory,
                Web = new global::Microsoft.AI.Foundry.Local.Configuration.WebService { Urls = "http://127.0.0.1:0" },
            };
            await FoundryLocalManager.CreateAsync(config, logger, ct).ConfigureAwait(false);
        }

        await RegisterExecutionProvidersBestEffortAsync(ct).ConfigureAwait(false);
    }

    private async Task RegisterExecutionProvidersBestEffortAsync(CancellationToken ct)
    {
        var manager = FoundryLocalManager.Instance;
        try
        {
            await WithTimeoutAsync(manager.DownloadAndRegisterEpsAsync(ct), DownloadTimeout, "Foundry execution provider registration", ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Runtime.InteropServices.ExternalException)
        {
            Warn_registering_Foundry_Local_execution_(logger, error);
        }
    }

    public async Task<IReadOnlyList<FoundryCatalogModel>> ListCatalogAsync(CancellationToken ct)
    {
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var models = await catalog.ListModelsAsync(ct).ConfigureAwait(false);
        return [.. models.Select(MapModel)];
    }

    public async Task<IReadOnlyList<FoundryCatalogModel>> ListCachedAsync(CancellationToken ct)
    {
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var models = await catalog.GetCachedModelsAsync(ct).ConfigureAwait(false);
        return [.. models.Select(MapModel)];
    }

    public async Task<IReadOnlyList<ModelId>> ListLoadedAsync(CancellationToken ct)
    {
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var models = await catalog.GetLoadedModelsAsync(ct).ConfigureAwait(false);
        return [.. models.Select(static m => new ModelId(string.IsNullOrWhiteSpace(m.Alias) ? m.Id : m.Alias))];
    }

    public async Task DownloadAsync(string modelId, Action<float> onProgress, CancellationToken ct)
    {
        var model = await ResolveModelAsync(modelId, ct).ConfigureAwait(false);
        await model.DownloadAsync(onProgress, ct).ConfigureAwait(false);
    }

    public async Task LoadAsync(string modelId, CancellationToken ct)
    {
        var model = await ResolveModelAsync(modelId, ct).ConfigureAwait(false);
        await model.LoadAsync(ct).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string modelId, CancellationToken ct)
    {
        if (_audioModels.TryRemove(modelId, out var loaded))
        {
            await loaded.UnloadAsync(logger).ConfigureAwait(false);
        }

        var model = await ResolveModelAsync(modelId, ct).ConfigureAwait(false);
        try
        {
            await model.UnloadAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_unloading_Foundry_Local_model_before(logger, error, modelId);
        }

        await model.RemoveFromCacheAsync(ct).ConfigureAwait(false);
    }

    public async Task<Uri> StartWebServiceAsync(CancellationToken ct)
    {
        var manager = FoundryLocalManager.Instance;
        await manager.StartWebServiceAsync(ct).ConfigureAwait(false);
        var urls = manager.Urls;
        if (urls is null || urls.Length == 0 || string.IsNullOrWhiteSpace(urls[0]))
        {
            throw new InvalidOperationException("Foundry Local web service started without reporting a listening URL.");
        }

        return new Uri(urls[0].TrimEnd('/') + "/v1", UriKind.Absolute);
    }

    public async Task<string> TranscribeFileAsync(string modelId, string audioFilePath, CancellationToken ct)
    {
        var loaded = _audioModels.GetOrAdd(modelId, id => new FoundryLocalAudioModel(id, logger));
        return await loaded.TranscribeAsync(audioFilePath, ct).ConfigureAwait(false);
    }

    public async Task UnloadAsync(string modelId, CancellationToken ct)
    {
        if (_audioModels.TryRemove(modelId, out var loaded))
        {
            await loaded.UnloadAsync(logger).ConfigureAwait(false);
            return;
        }

        try
        {
            var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
            var model = await catalog.GetModelAsync(modelId, ct).ConfigureAwait(false)
                ?? await catalog.GetModelVariantAsync(modelId, ct).ConfigureAwait(false);
            if (model is not null)
            {
                await model.UnloadAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_unloading_Foundry_Local_model(logger, error, modelId);
        }
    }

    internal static async Task<IModel> ResolveModelAsync(string modelId, CancellationToken ct)
    {
        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        var model = await catalog.GetModelAsync(modelId, ct).ConfigureAwait(false)
            ?? await catalog.GetModelVariantAsync(modelId, ct).ConfigureAwait(false);
        return model ?? throw new ArgumentException($"Model '{modelId}' was not found in the Foundry Local catalog.");
    }

    internal static async Task WithTimeoutAsync(Task task, TimeSpan timeout, string operation, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, cts.Token)).ConfigureAwait(false);
        if (completed != task)
        {
            throw new TimeoutException($"{operation} timed out after {timeout.TotalMinutes:F0} minutes.");
        }

        await task.ConfigureAwait(false);
    }

    private static FoundryCatalogModel MapModel(IModel model)
    {
        var info = model.Info;
        var ep = info.Runtime?.ExecutionProvider;
        var hasNpu = IsNpu(info.Runtime?.DeviceType.ToString(), ep)
            || model.Variants.Any(static v => IsNpu(v.Info.Runtime?.DeviceType.ToString(), v.Info.Runtime?.ExecutionProvider));
        long? bytes = info.FileSizeMb is > 0 and var mb ? mb * MiB : null;
        return new FoundryCatalogModel(model.Id, model.Alias, info.Task, bytes, info.SupportsToolCalling == true, hasNpu, ep);
    }

    private static bool IsNpu(string? deviceType, string? executionProvider)
        => (deviceType?.Contains("NPU", StringComparison.OrdinalIgnoreCase) == true)
            || (executionProvider?.Contains("QNN", StringComparison.OrdinalIgnoreCase) == true)
            || (executionProvider?.Contains("NPU", StringComparison.OrdinalIgnoreCase) == true);

    [LoggerMessage(Level = global::Microsoft.Extensions.Logging.LogLevel.Warning, Message = "registering Foundry Local execution providers")]
    private static partial void Warn_registering_Foundry_Local_execution_(ILogger logger, Exception exception);
    [LoggerMessage(Level = global::Microsoft.Extensions.Logging.LogLevel.Warning, Message = "unloading Foundry Local model '{modelId}' before cache removal")]
    private static partial void Warn_unloading_Foundry_Local_model_before(ILogger logger, Exception exception, string modelId);
    [LoggerMessage(Level = global::Microsoft.Extensions.Logging.LogLevel.Warning, Message = "unloading Foundry Local model '{modelId}'")]
    private static partial void Warn_unloading_Foundry_Local_model(ILogger logger, Exception exception, string modelId);
}
