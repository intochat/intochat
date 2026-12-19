using System.ClientModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices.Runtimes;
using IntoChat.OS.Modules.Devices.Runtimes.OpenAiCompat;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI;

namespace IntoChat.OS.Modules.Devices;

internal sealed partial class OpenAiCompatRuntime : ILocalRuntime, IDisposable
{
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromMilliseconds(1200);
    internal static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);

    private sealed record CachedSnapshot(RuntimeStatus Status, ModelCard[] Models);

    private readonly string _name;
    private readonly Uri _baseUrl;
    private readonly Uri _modelsUri;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly ILogger<OpenAiCompatRuntime> _logger;
    private readonly TtlProbeCache<CachedSnapshot> _cache;

    internal OpenAiCompatRuntime(
        string name,
        Uri baseUrl,
        HttpClient http,
        TimeProvider? clock = null,
        ILogger<OpenAiCompatRuntime>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(baseUrl);
        _logger = logger ?? NullLogger<OpenAiCompatRuntime>.Instance;
        ArgumentNullException.ThrowIfNull(http);
        _name = name.Trim();
        _baseUrl = baseUrl;
        var root = new Uri(baseUrl.AbsoluteUri.TrimEnd('/') + "/", UriKind.Absolute);
        _modelsUri = new Uri(root, "models");
        _http = http;
        _clock = clock ?? TimeProvider.System;
        _cache = new TtlProbeCache<CachedSnapshot>(_clock, CacheTtl);
        Id = RuntimeId.OpenAiCompat(_name);
    }

    public RuntimeId Id { get; }

    public async Task<RuntimeStatus> Probe(CancellationToken ct)
        => (await ReadSnapshotAsync(ct).ConfigureAwait(false)).Status;

    public IAsyncEnumerable<ModelCard> Catalog(CancellationToken ct) => Installed(ct);

    public async IAsyncEnumerable<ModelCard> Installed([EnumeratorCancellation] CancellationToken ct)
    {
        var snapshot = await ReadSnapshotAsync(ct).ConfigureAwait(false);
        foreach (var card in snapshot.Models)
        {
            ct.ThrowIfCancellationRequested();
            yield return card;
        }
    }

    public async IAsyncEnumerable<InstallProgress> Install(ModelId id, [EnumeratorCancellation] CancellationToken ct)
    {
        InvalidateCache();
        await Task.CompletedTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        yield return new InstallProgress(id, InstallState.Failed, 0, 0, 0, NoDownloadsMessage);
    }

    public Task Remove(ModelId id, CancellationToken ct)
    {
        InvalidateCache();
        throw new NotSupportedException(NoDownloadsMessage);
    }

    public IChatClient Chat(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        var options = new OpenAIClientOptions { Endpoint = _baseUrl };
        return new OpenAIClient(new ApiKeyCredential("local"), options).GetChatClient(id.Value).AsIChatClient();
    }

    public ISpeechToTextClient? Hear(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        var options = new OpenAIClientOptions { Endpoint = _baseUrl };
        return new OpenAIClient(new ApiKeyCredential("local"), options).GetAudioClient(id.Value).AsISpeechToTextClient();
    }

    public ITextToSpeechClient? Speak(ModelId id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        var options = new OpenAIClientOptions { Endpoint = _baseUrl };
        return new OpenAIClient(new ApiKeyCredential("local"), options).GetAudioClient(id.Value).AsITextToSpeechClient();
    }

    public void Dispose() => _cache.Dispose();

    private void InvalidateCache() => _cache.Invalidate();

    private Task<CachedSnapshot> ReadSnapshotAsync(CancellationToken ct)
        => _cache.GetOrCreateAsync(_modelsUri.AbsoluteUri, FetchSnapshotAsync, ct);

    private async Task<CachedSnapshot> FetchSnapshotAsync(CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(RequestTimeout, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            using var response = await _http.GetAsync(_modelsUri, linked.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new CachedSnapshot(new RuntimeStatus(Id, Reachable: false, Version: null, Endpoint: _baseUrl), []);
            }

            var body = await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
            return new CachedSnapshot(new RuntimeStatus(Id, Reachable: true, Version: null, Endpoint: _baseUrl), ParseCards(body));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            Warn_probing_OpenAI_compatible_runtime_at(_logger, error, _name, _modelsUri);
            return new CachedSnapshot(new RuntimeStatus(Id, Reachable: false, Version: null, Endpoint: _baseUrl), []);
        }
    }

    private ModelCard[] ParseCards(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) { return []; }

        ModelsResponse? parsed;
        try { parsed = JsonSerializer.Deserialize(body, OpenAiCompatJson.Default.ModelsResponse); }
        catch (JsonException error)
        {
            Warn_listing_models_from_OpenAI_compatibl(_logger, error, _name, _modelsUri);
            return [];
        }

        if (parsed?.Data is null || parsed.Data.Length == 0) { return []; }

        var cards = new List<ModelCard>(parsed.Data.Length);
        foreach (var entry in parsed.Data)
        {
            if (string.IsNullOrWhiteSpace(entry.Id)) { continue; }
            cards.Add(KnownModels.Find(entry.Id) ?? new ModelCard(
                Id: new ModelId(entry.Id),
                Provider: AiProvider.OpenAICompatible,
                Family: _name,
                Name: entry.Id,
                Where: Where.Device,
                Can: InferAbilities(entry.Id),
                Tier: Tier.Balanced));
        }

        return [.. cards];
    }

    internal static Abilities InferAbilities(string modelId)
    {
        var lower = modelId.Trim().ToLowerInvariant();
        if (lower.Contains("tts", StringComparison.Ordinal)
            || lower.Contains("mimvox", StringComparison.Ordinal)
            || lower.Contains("omnivoice", StringComparison.Ordinal)
            || lower.Contains("kokoro", StringComparison.Ordinal)
            || lower.Contains("orpheus", StringComparison.Ordinal)
            || lower.Contains("supertonic", StringComparison.Ordinal)
            || lower.Contains("chatterbox", StringComparison.Ordinal))
        {
            return Abilities.Speak;
        }

        if (lower.Contains("whisper", StringComparison.Ordinal)
            || lower.Contains("transcribe", StringComparison.Ordinal)
            || lower.Contains("asr", StringComparison.Ordinal))
        {
            return Abilities.Hear;
        }

        return Abilities.Text | Abilities.Tools;
    }

    private string NoDownloadsMessage => $"{_name} has no downloads; load the model in {_name}.";

    [LoggerMessage(Level = LogLevel.Warning, Message = "probing OpenAI-compatible runtime '{name}' at {modelsUri}")]
    private static partial void Warn_probing_OpenAI_compatible_runtime_at(ILogger logger, Exception exception, string name, Uri modelsUri);
    [LoggerMessage(Level = LogLevel.Warning, Message = "listing models from OpenAI-compatible runtime '{name}' at {modelsUri}")]
    private static partial void Warn_listing_models_from_OpenAI_compatibl(ILogger logger, Exception exception, string name, Uri modelsUri);
}
