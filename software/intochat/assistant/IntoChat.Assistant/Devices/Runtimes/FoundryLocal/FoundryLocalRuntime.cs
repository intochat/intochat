using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices.Runtimes.FoundryLocal;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.Devices;

internal sealed partial class FoundryLocalRuntime(
    FoundryLocalHost host,
    ILogger<FoundryLocalRuntime>? logger = null) : ILocalRuntime
{
    private readonly ILogger<FoundryLocalRuntime> _logger = logger ?? NullLogger<FoundryLocalRuntime>.Instance;
    private const string SdkVersion = "2.5.0";
    private const long GiB = 1024L * 1024L * 1024L;

    public RuntimeId Id => RuntimeId.FoundryLocal;

    public async Task<RuntimeStatus> Probe(CancellationToken ct)
    {
        try
        {
            _ = await host.ListCatalogAsync(ct).ConfigureAwait(false);
            return new RuntimeStatus(Id, Reachable: true, Version: SdkVersion, Endpoint: host.WebServiceEndpoint);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_probing_Foundry_Local_runtime(_logger, error);
            return new RuntimeStatus(Id, Reachable: false, Version: null, Endpoint: null);
        }
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        IReadOnlyList<FoundryCatalogModel> models;
        try { models = await host.ListCatalogAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_listing_Foundry_Local_catalog(_logger, error);
            yield break;
        }

        foreach (var model in models)
        {
            ct.ThrowIfCancellationRequested();
            yield return ToCard(model);
        }
    }

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        IReadOnlyList<FoundryCatalogModel> models;
        try { models = await host.ListCachedAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_listing_cached_Foundry_Local_models(_logger, error);
            yield break;
        }

        foreach (var model in models)
        {
            ct.ThrowIfCancellationRequested();
            yield return ToCard(model);
        }
    }

    public async Task<IReadOnlyCollection<ModelId>> Loaded(CancellationToken ct)
    {
        try { return await host.ListLoadedAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_listing_loaded_Foundry_Local_models(_logger, error);
            return [];
        }
    }

    public async Task InstallAsync(ModelId id, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        var totalBytes = await TryReadModelSizeAsync(id.Value, ct).ConfigureAwait(false);
        double lastPercent = 0;
        long lastBytes = 0;

        try
        {
            await host.DownloadAsync(id.Value, rawPercent =>
            {
                var pct = Math.Clamp((double)rawPercent, 0d, 100d);
                var bytes = totalBytes > 0 ? (long)Math.Round(totalBytes * pct / 100d) : 0L;
                lastPercent = pct;
                lastBytes = bytes;
                progress?.Report(new InstallProgress(id, InstallState.Downloading, pct, bytes, totalBytes));
            }, ct).ConfigureAwait(false);

            progress?.Report(new InstallProgress(id, InstallState.Verifying, 100, totalBytes, totalBytes));
            await host.LoadAsync(id.Value, ct).ConfigureAwait(false);
            progress?.Report(new InstallProgress(id, InstallState.Ready, 100, totalBytes, totalBytes));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_installing_Foundry_Local_model(_logger, error, id.Value);
            progress?.Report(new InstallProgress(id, InstallState.Failed, lastPercent, lastBytes, totalBytes, error.Message));
        }
    }

    private async Task<long> TryReadModelSizeAsync(string modelId, CancellationToken ct)
    {
        try
        {
            var catalog = await host.ListCatalogAsync(ct).ConfigureAwait(false);
            var matched = catalog.FirstOrDefault(m =>
                string.Equals(m.Alias, modelId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Id, modelId, StringComparison.OrdinalIgnoreCase));
            return matched?.FileSizeBytes ?? 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            Warn_reading_Foundry_Local_model_size_for(_logger, error, modelId);
            return 0;
        }
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<InstallProgress>();
        var progress = new DirectChannelProgress(channel.Writer);
        var installTask = RunInstallToChannelAsync(id, progress, channel.Writer, ct);

        await foreach (var item in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            yield return item;
        }

        await installTask.ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Forwards channel producer fault to ChannelWriter<T> consumer.")]
    private async Task RunInstallToChannelAsync(
        ModelId id,
        IProgress<InstallProgress> progress,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        try
        {
            await InstallAsync(id, progress, ct).ConfigureAwait(false);
            writer.TryComplete();
        }
        catch (Exception ex)
        {
            writer.TryComplete(ex);
        }
    }

    private sealed partial class DirectChannelProgress(ChannelWriter<InstallProgress> writer) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => writer.TryWrite(value);
    }

    public Task Remove(ModelId id, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        return host.RemoveAsync(id.Value, ct);
    }

    public IChatClient Chat(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        return new DeferredFoundryChatClient(host, id);
    }

    public ISpeechToTextClient? Hear(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        return new FoundrySpeechToTextClient(host, id);
    }

    internal static ModelCard ToCard(FoundryCatalogModel model)
    {
        var key = !string.IsNullOrWhiteSpace(model.Alias) ? model.Alias : model.Id;
        var catalogued = KnownModels.Find(key) ?? KnownModels.Find(model.Id);
        if (catalogued is not null)
        {
            return model.FileSizeBytes is > 0 and var bytes ? catalogued with { Bytes = bytes } : catalogued;
        }

        var isAsr = model.Task?.Contains("speech", StringComparison.OrdinalIgnoreCase) == true
            || string.Equals(model.Task, "asr", StringComparison.OrdinalIgnoreCase)
            || key.Contains("whisper", StringComparison.OrdinalIgnoreCase);
        var abilities = isAsr ? Abilities.Hear : Abilities.Text | (model.SupportsToolCalling ? Abilities.Tools : Abilities.None);
        var tier = model.FileSizeBytes switch
        {
            > 0 and < 4L * GiB => Tier.Fast,
            > 0 and < 12L * GiB => Tier.Balanced,
            >= 12L * GiB => Tier.Deep,
            _ => Tier.Balanced,
        };

        return new ModelCard(new ModelId(key), AiProvider.FoundryLocal, FamilyOf(key), key, Where.Device, abilities, tier, null, model.FileSizeBytes);
    }

    private static string FamilyOf(string key)
    {
        var dash = key.IndexOf('-', StringComparison.Ordinal);
        var head = dash > 0 ? key[..dash] : key;
        return head.Length > 0 ? char.ToUpperInvariant(head[0]) + head[1..] : "Foundry";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing Foundry Local runtime")]
    private static partial void Warn_probing_Foundry_Local_runtime(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing Foundry Local catalog")]
    private static partial void Warn_listing_Foundry_Local_catalog(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing cached Foundry Local models")]
    private static partial void Warn_listing_cached_Foundry_Local_models(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing loaded Foundry Local models")]
    private static partial void Warn_listing_loaded_Foundry_Local_models(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading Foundry Local model size for '{Value0}'")]
    private static partial void Warn_reading_Foundry_Local_model_size_for(ILogger logger, Exception exception, object Value0);
    [LoggerMessage(Level = LogLevel.Warning, Message = "installing Foundry Local model '{Value0}'")]
    private static partial void Warn_installing_Foundry_Local_model(ILogger logger, Exception exception, object Value0);
}
