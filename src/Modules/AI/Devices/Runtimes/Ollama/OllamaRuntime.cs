using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes;
using IntoChat.OS.Modules.Devices.Runtimes.Ollama;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OllamaSharp;
using OllamaSharp.Models;
using OllamaSharp.Models.Exceptions;

namespace IntoChat.OS.Modules.Devices;

public sealed partial class OllamaRuntime : ILocalRuntime, IDisposable
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly IOptionsMonitor<DevicesOptions> _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<OllamaRuntime> _logger;
    private readonly TtlProbeCache<RuntimeStatus> _probeCache;
    private readonly TtlProbeCache<ModelCard[]> _installedCache;

    internal OllamaRuntime(
        HttpClient http,
        IOptionsMonitor<DevicesOptions> options,
        TimeProvider clock,
        ILogger<OllamaRuntime>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _logger = logger ?? NullLogger<OllamaRuntime>.Instance;
        _probeCache = new TtlProbeCache<RuntimeStatus>(_clock, CacheTtl);
        _installedCache = new TtlProbeCache<ModelCard[]>(_clock, CacheTtl);
    }

    public RuntimeId Id => RuntimeId.Ollama;

    private Uri Endpoint => DevicesOptions.ValidateHttpUrl(_options.CurrentValue.Ollama.Endpoint, "Ollama.Endpoint");

    private TimeSpan ProbeTimeout => TimeSpan.FromMilliseconds(Math.Clamp(_options.CurrentValue.Ollama.ProbeTimeoutMs, 100, 60_000));

    internal static SocketsHttpHandler CreateHttpHandler() => new()
    {
        ConnectCallback = static async (context, ct) =>
        {
            var host = string.Equals(context.DnsEndPoint.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                ? System.Net.IPAddress.Loopback.ToString()
                : context.DnsEndPoint.Host;
            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                await socket.ConnectAsync(host, context.DnsEndPoint.Port, ct).ConfigureAwait(false);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    private (OllamaApiClient Client, bool Dispose) CreateApiClient(Uri endpoint)
    {
        _http.BaseAddress ??= endpoint;
        return Uri.Equals(_http.BaseAddress, endpoint)
            ? (new OllamaApiClient(_http), false)
            : (new OllamaApiClient(endpoint), true);
    }

    private void InvalidateCache()
    {
        _probeCache.Invalidate();
        _installedCache.Invalidate();
    }

    private bool IsKnownUnreachable(Uri endpoint)
        => _probeCache.TryPeek(endpoint.AbsoluteUri, out var cached) && cached is { Reachable: false };

    public Task<RuntimeStatus> Probe(CancellationToken ct)
    {
        var endpoint = Endpoint;
        return _probeCache.GetOrCreateAsync(endpoint.AbsoluteUri, token => FetchProbeAsync(endpoint, token), ct);
    }

    private async Task<RuntimeStatus> FetchProbeAsync(Uri endpoint, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(ProbeTimeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        var (client, dispose) = CreateApiClient(endpoint);
        try
        {
            var version = await client.GetVersionAsync(linked.Token).ConfigureAwait(false);
            return new RuntimeStatus(Id, Reachable: true, Version: string.IsNullOrWhiteSpace(version) ? null : version, Endpoint: endpoint);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or OllamaException)
        {
            Warn_probing_Ollama_at(_logger, error, endpoint);
            return new RuntimeStatus(Id, Reachable: false, Version: null, Endpoint: endpoint);
        }
        finally
        {
            if (dispose) { client.Dispose(); }
        }
    }

    public async IAsyncEnumerable<ModelCard> Catalog([EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var card in KnownModels.All)
        {
            ct.ThrowIfCancellationRequested();
            if (card.Provider == AiProvider.Ollama) { yield return card; }
        }
    }

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        var cards = await ReadInstalledAsync(ct).ConfigureAwait(false);
        foreach (var card in cards)
        {
            ct.ThrowIfCancellationRequested();
            yield return card;
        }
    }

    private Task<ModelCard[]> ReadInstalledAsync(CancellationToken ct)
    {
        var endpoint = Endpoint;
        if (IsKnownUnreachable(endpoint)) { return Task.FromResult<ModelCard[]>([]); }
        return _installedCache.GetOrCreateAsync(
            endpoint.AbsoluteUri,
            token => IsKnownUnreachable(endpoint) ? Task.FromResult<ModelCard[]>([]) : FetchInstalledAsync(endpoint, token),
            ct);
    }

    private async Task<ModelCard[]> FetchInstalledAsync(Uri endpoint, CancellationToken ct)
    {
        var (client, dispose) = CreateApiClient(endpoint);
        try
        {
            var models = await ListModelsSafeAsync(client, endpoint, ct).ConfigureAwait(false);
            if (models.Length == 0) { return []; }
            return await MapTagCardsAsync(client, models, ct).ConfigureAwait(false);
        }
        finally
        {
            if (dispose) { client.Dispose(); }
        }
    }

    private async Task<ModelCard[]> MapTagCardsAsync(OllamaApiClient client, Model[] models, CancellationToken ct)
    {
        var cards = new List<ModelCard>(models.Length);
        foreach (var tag in models)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(tag.Name)) { continue; }
            var show = OllamaCards.FindCatalogued(tag.Name) is null ? await ReadShowAsync(client, tag.Name, ct).ConfigureAwait(false) : null;
            cards.Add(OllamaCards.FromTag(tag, show));
        }

        return [.. cards];
    }

    private async Task<Model[]> ListModelsSafeAsync(OllamaApiClient client, Uri endpoint, CancellationToken ct)
    {
        try
        {
            using var timeout = new CancellationTokenSource(MetadataTimeout, _clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            return [.. await client.ListLocalModelsAsync(linked.Token).ConfigureAwait(false)];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or OllamaException)
        {
            Warn_listing_Ollama_models_from(_logger, error, endpoint);
            return [];
        }
    }

    public void Dispose()
    {
        _probeCache.Dispose();
        _installedCache.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing Ollama at {endpoint}")]
    private static partial void Warn_probing_Ollama_at(ILogger logger, Exception exception, Uri endpoint);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing Ollama models from {endpoint}")]
    private static partial void Warn_listing_Ollama_models_from(ILogger logger, Exception exception, Uri endpoint);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading loaded Ollama models from {endpoint}")]
    private static partial void Warn_reading_loaded_Ollama_models_from(ILogger logger, Exception exception, Uri endpoint);
    [LoggerMessage(Level = LogLevel.Warning, Message = "reading Ollama model details for '{modelName}'")]
    private static partial void Warn_reading_Ollama_model_details_for(ILogger logger, Exception exception, string modelName);
}
