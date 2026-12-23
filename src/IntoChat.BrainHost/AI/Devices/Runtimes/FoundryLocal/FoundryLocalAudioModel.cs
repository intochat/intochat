using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging;
using FoundryRequest = Microsoft.AI.Foundry.Local.Request;

namespace IntoChat.Modules.Devices.Runtimes.FoundryLocal;

internal sealed partial class FoundryLocalAudioModel(string modelId, ILogger logger)
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IModel? _model;
    private IModel? _cpuFallback;
    private bool _cudaFailed;

    public async Task<string> TranscribeAsync(string audioFilePath, CancellationToken ct)
    {
        var active = await EnsureLoadedAsync(ct).ConfigureAwait(false);
        try
        {
            return await RunAudioSessionAsync(active, audioFilePath, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (!_cudaFailed && IsCudaError(error))
        {
            logger.LogWarning(error, "CUDA inference failed on {ModelId}; falling back to CPU variant.", active.Id);
            var cpu = await SwitchToCpuVariantAsync(active, ct).ConfigureAwait(false);
            return await RunAudioSessionAsync(cpu, audioFilePath, ct).ConfigureAwait(false);
        }
    }

    public async Task UnloadAsync(ILogger log)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = _cpuFallback ?? _model;
            _cpuFallback = null;
            _model = null;
            if (target is not null)
            {
                await UnloadModelBestEffortAsync(target, log).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IModel> EnsureLoadedAsync(CancellationToken ct)
    {
        if ((_cpuFallback ?? _model) is { } ready) { return ready; }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if ((_cpuFallback ?? _model) is { } loaded) { return loaded; }

            var model = await SdkFoundryLocalApi.ResolveModelAsync(modelId, ct).ConfigureAwait(false);
            await SdkFoundryLocalApi.WithTimeoutAsync(model.DownloadAsync(ct: ct), DownloadTimeout, "Foundry Local audio download", ct).ConfigureAwait(false);
            await SdkFoundryLocalApi.WithTimeoutAsync(model.LoadAsync(ct), LoadTimeout, "Foundry Local audio load", ct).ConfigureAwait(false);
            _model = model;
            return model;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IModel> SwitchToCpuVariantAsync(IModel failedModel, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cpuFallback is { } existing) { return existing; }

            _cudaFailed = true;
            await UnloadFailedCudaModelBestEffortAsync(failedModel).ConfigureAwait(false);
            var cpuModel = await ResolveCpuVariantAsync(failedModel, ct).ConfigureAwait(false);
            await SdkFoundryLocalApi.WithTimeoutAsync(cpuModel.DownloadAsync(ct: ct), DownloadTimeout, "Foundry Local CPU fallback download", ct).ConfigureAwait(false);
            await SdkFoundryLocalApi.WithTimeoutAsync(cpuModel.LoadAsync(ct), LoadTimeout, "Foundry Local CPU fallback load", ct).ConfigureAwait(false);
            _cpuFallback = cpuModel;
            return cpuModel;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task UnloadFailedCudaModelBestEffortAsync(IModel failedModel)
    {
        try
        {
            await failedModel.UnloadAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or ObjectDisposedException or System.Runtime.InteropServices.ExternalException)
        {
            Warn_unloading_CUDA_Foundry_Local_model_b(logger, error);
        }
    }

    private static async Task UnloadModelBestEffortAsync(IModel target, ILogger log)
    {
        try
        {
            await target.UnloadAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or ObjectDisposedException or System.Runtime.InteropServices.ExternalException)
        {
            Warn_unloading_Foundry_Local_audio_model(log, error, target.Id);
        }
    }

    private static async Task<IModel> ResolveCpuVariantAsync(IModel failedModel, CancellationToken ct)
    {
        var cpuVariant = failedModel.Variants
            .FirstOrDefault(static v => v.Id.Contains("generic-cpu", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"CUDA inference failed and no CPU variant was found for '{failedModel.Alias ?? failedModel.Id}'.");

        var catalog = await FoundryLocalManager.Instance.GetCatalogAsync(ct).ConfigureAwait(false);
        return await catalog.GetModelVariantAsync(cpuVariant.Id, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"CPU variant '{cpuVariant.Id}' was not found in the Foundry Local catalog.");
    }

    private static async Task<string> RunAudioSessionAsync(IModel model, string audioFilePath, CancellationToken ct)
    {
        using var session = new AudioSession(model);
        using var request = new FoundryRequest();
        request.AddItem(new AudioItem(audioFilePath));
        using var response = await session.ProcessRequestAsync(request, ct).ConfigureAwait(false);
        return response
            .OfType<SpeechResultItem>()
            .Select(static item => item.Text)
            .FirstOrDefault(static text => !string.IsNullOrWhiteSpace(text))
            ?.Trim()
            ?? string.Empty;
    }

    private static bool IsCudaError(Exception error)
        => error.ToString().Contains("CUDNN", StringComparison.OrdinalIgnoreCase)
            || error.ToString().Contains("CUDA", StringComparison.OrdinalIgnoreCase)
            || error.GetType().Name.Contains("OnnxRuntimeGenAI", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = global::Microsoft.Extensions.Logging.LogLevel.Warning, Message = "unloading Foundry Local audio model '{Value0}'")]
    private static partial void Warn_unloading_Foundry_Local_audio_model(ILogger logger, Exception exception, object Value0);
    [LoggerMessage(Level = global::Microsoft.Extensions.Logging.LogLevel.Warning, Message = "unloading CUDA Foundry Local model before CPU fallback")]
    private static partial void Warn_unloading_CUDA_Foundry_Local_model_b(ILogger logger, Exception exception);
}
