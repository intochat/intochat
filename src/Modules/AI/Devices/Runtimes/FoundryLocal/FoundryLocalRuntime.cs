using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes.FoundryLocal;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace IntoChat.OS.Modules.Devices;

internal sealed partial class FoundryLocalRuntime(
    FoundryLocalHost host,
    IHardwareProbe? hardware = null,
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
            var models = await host.ListCatalogAsync(ct).ConfigureAwait(false);
            if (models.Any(static m => m.HasNpuVariant))
            {
                hardware?.ReportNpu();
            }
            return new RuntimeStatus(Id, Reachable: true, Version: SdkVersion, Endpoint: host.WebServiceEndpoint);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Warn_probing_Foundry_Local_runtime(_logger, error);
            return new RuntimeStatus(Id, Reachable: false, Version: null, Endpoint: null);
        }
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        IReadOnlyList<FoundryCatalogModel> models;
        try
        {
            models = await host.ListCatalogAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Warn_listing_Foundry_Local_catalog(_logger, error);
            yield break;
        }

        if (models.Any(static m => m.HasNpuVariant))
        {
            hardware?.ReportNpu();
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
        try
        {
            models = await host.ListCachedAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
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
        try
        {
            return await host.ListLoadedAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Warn_listing_loaded_Foundry_Local_models(_logger, error);
            return [];
        }
    }

    public async Task InstallAsync(ModelId id, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);

        long totalBytes = 0;
        try
        {
            var catalog = await host.ListCatalogAsync(ct).ConfigureAwait(false);
            var matched = catalog.FirstOrDefault(m =>
                string.Equals(m.Alias, id.Value, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Id, id.Value, StringComparison.OrdinalIgnoreCase));
            totalBytes = matched?.FileSizeBytes ?? 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Warn_reading_Foundry_Local_model_size_for(_logger, error, id.Value);
        }

        double lastPercent = 0;
        long lastBytes = 0;

        try
        {
            // Microsoft.AI.Foundry.Local 2.5.0 reports download progress on a 0..100 float scale.
            await host.DownloadAsync(
                id.Value,
                rawPercent =>
                {
                    var pct = Math.Clamp((double)rawPercent, 0d, 100d);
                    var bytes = totalBytes > 0 ? (long)Math.Round(totalBytes * pct / 100d) : 0L;
                    lastPercent = pct;
                    lastBytes = bytes;
                    progress?.Report(new InstallProgress(id, InstallState.Downloading, pct, bytes, totalBytes));
                },
                ct).ConfigureAwait(false);

            progress?.Report(new InstallProgress(id, InstallState.Verifying, 100, totalBytes, totalBytes));
            await host.LoadAsync(id.Value, ct).ConfigureAwait(false);
            progress?.Report(new InstallProgress(id, InstallState.Ready, 100, totalBytes, totalBytes));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            Warn_installing_Foundry_Local_model(_logger, error, id.Value);
            progress?.Report(new InstallProgress(
                id,
                InstallState.Failed,
                lastPercent,
                lastBytes,
                totalBytes,
                error.Message));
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

        var abilities = isAsr
            ? Abilities.Hear
            : Abilities.Text | (model.SupportsToolCalling ? Abilities.Tools : Abilities.None);

        var tier = model.FileSizeBytes switch
        {
            > 0 and < 4L * GiB => Tier.Fast,
            > 0 and < 12L * GiB => Tier.Balanced,
            >= 12L * GiB => Tier.Deep,
            _ => Tier.Balanced,
        };

        var family = FamilyOf(key);
        return new ModelCard(
            Id: new ModelId(key),
            Provider: AiProvider.FoundryLocal,
            Family: family,
            Name: key,
            Where: Where.Device,
            Can: abilities,
            Tier: tier,
            Price: null,
            Bytes: model.FileSizeBytes);
    }

    private static string FamilyOf(string key)
    {
        var dash = key.IndexOf('-', StringComparison.Ordinal);
        var head = dash > 0 ? key[..dash] : key;
        return head.Length > 0 ? char.ToUpperInvariant(head[0]) + head[1..] : "Foundry";
    }

    private sealed partial class DeferredFoundryChatClient(FoundryLocalHost host, ModelId modelId) : IChatClient
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private IChatClient? _inner;

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var client = await EnsureClientAsync(cancellationToken).ConfigureAwait(false);
            return await client.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var client = await EnsureClientAsync(cancellationToken).ConfigureAwait(false);
            await foreach (var update in client.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : _inner?.GetService(serviceType, serviceKey);

        public void Dispose()
        {
            _inner?.Dispose();
            _gate.Dispose();
        }

        private async Task<IChatClient> EnsureClientAsync(CancellationToken ct)
        {
            if (_inner is { } ready)
            {
                return ready;
            }

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (_inner is { } loaded)
                {
                    return loaded;
                }

                var endpoint = await host.EnsureWebServiceAsync(ct).ConfigureAwait(false);
                var created = new OpenAIClient(
                        new ApiKeyCredential("foundry-local"),
                        new OpenAIClientOptions { Endpoint = endpoint })
                    .GetChatClient(modelId.Value)
                    .AsIChatClient();
                _inner = created;
                return created;
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    private sealed partial class FoundrySpeechToTextClient(FoundryLocalHost host, ModelId modelId) : ISpeechToTextClient, IAsyncDisposable
    {
        private readonly SpeechToTextClientMetadata _metadata = new("foundry-local", null, modelId.Value);

        public async Task<SpeechToTextResponse> GetTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(audioSpeechStream);

            string? tempPath = null;
            var filePath = TryGetExistingFilePath(options);
            if (filePath is null)
            {
                tempPath = Path.Combine(Path.GetTempPath(), $"fl_hear_{Guid.NewGuid():N}.wav");
                await using (var file = File.Create(tempPath))
                {
                    await audioSpeechStream.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                }
                filePath = tempPath;
            }

            try
            {
                var targetModel = !string.IsNullOrWhiteSpace(options?.ModelId) ? options.ModelId : modelId.Value;
                var text = await host.TranscribeFileAsync(targetModel, filePath, cancellationToken).ConfigureAwait(false);
                return new SpeechToTextResponse(text) { ModelId = targetModel };
            }
            finally
            {
                if (tempPath is not null && File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        public async IAsyncEnumerable<SpeechToTextResponseUpdate> GetStreamingTextAsync(
            Stream audioSpeechStream,
            SpeechToTextOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var response = await GetTextAsync(audioSpeechStream, options, cancellationToken).ConfigureAwait(false);
            yield return new SpeechToTextResponseUpdate(response.Text) { ModelId = response.ModelId };
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            if (serviceKey is not null)
            {
                return null;
            }
            if (serviceType == typeof(SpeechToTextClientMetadata))
            {
                return _metadata;
            }
            return serviceType.IsInstanceOfType(this) ? this : null;
        }

        public void Dispose() { }

        public ValueTask DisposeAsync()
            => new(host.UnloadAsync(modelId.Value, CancellationToken.None));

        private static string? TryGetExistingFilePath(SpeechToTextOptions? options)
            => options?.AdditionalProperties is { } props
                && props.TryGetValue("filePath", out var raw)
                && raw is string path
                && !string.IsNullOrWhiteSpace(path)
                && File.Exists(path)
                ? path
                : null;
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
