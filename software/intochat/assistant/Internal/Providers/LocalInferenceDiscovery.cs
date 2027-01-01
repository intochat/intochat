using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed record LocalDiscoverySnapshot(
    LocalRuntimeStatusDto Ollama,
    LocalRuntimeStatusDto LlamaCpp,
    Uri OllamaUri,
    DateTimeOffset CapturedUtc);

internal interface ILocalInferenceDiscovery
{
    Task<LocalDiscoverySnapshot> DiscoverAsync(
        string? ollamaEndpointOverride = null,
        bool forceRefresh = false,
        CancellationToken ct = default);
}

internal sealed class LocalInferenceDiscovery(
    OllamaHttpClient ollamaHttp,
    LocalLlamaCppRuntime localLlama,
    TimeProvider clock,
    IOptions<AssistantOptions>? options = null) : ILocalInferenceDiscovery
{
    private static readonly Uri DefaultOllamaUri = new("http://127.0.0.1:11434/");
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, string[]> _ollamaCapabilitiesCache = new(StringComparer.Ordinal);
    private LocalDiscoverySnapshot? _cached;

    public async Task<LocalDiscoverySnapshot> DiscoverAsync(
        string? ollamaEndpointOverride = null,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var ollamaUri = ResolveOllamaUri(ollamaEndpointOverride);
        var now = clock.GetUtcNow();

        if (!forceRefresh
            && _cached is { } hit
            && hit.OllamaUri == ollamaUri
            && now - hit.CapturedUtc < CacheTtl)
        {
            return hit;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = clock.GetUtcNow();
            if (!forceRefresh
                && _cached is { } hit2
                && hit2.OllamaUri == ollamaUri
                && now - hit2.CapturedUtc < CacheTtl)
            {
                return hit2;
            }

            var (ollamaAvailable, ollamaModels) = await ProbeOllamaAsync(ollamaUri, ct).ConfigureAwait(false);
            var ggufs = localLlama.DiscoverModels();
            var llamaAvailable = localLlama.HasServerBinary && ggufs.Count > 0;
            var nameCounts = ggufs
                .GroupBy(static m => FormatDisplayName(m.Alias), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(static g => g.Key, static g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var llamaModels = ggufs
                .Select(m =>
                {
                    var baseName = FormatDisplayName(m.Alias);
                    var display = nameCounts.TryGetValue(baseName, out var count) && count > 1
                        ? $"{baseName} ({m.Alias})"
                        : baseName;
                    var sizeLabel = FormatGb(m.SizeBytes);
                    return new ModelDescriptorDto(
                        ModelId: $"llamacpp/{m.Alias}",
                        DisplayName: display,
                        Subtitle: $"{sizeLabel} · On-Device GGUF",
                        IsLocal: true)
                    {
                        Tags = ["GGUF", sizeLabel],
                    };
                })
                .ToArray();

            var snapshot = new LocalDiscoverySnapshot(
                Ollama: new LocalRuntimeStatusDto(
                    RuntimeId: "ollama",
                    DisplayName: "Ollama Local",
                    EndpointOrPath: ollamaUri.ToString().TrimEnd('/'),
                    IsAvailable: ollamaAvailable,
                    Models: ollamaModels),
                LlamaCpp: new LocalRuntimeStatusDto(
                    RuntimeId: "llamacpp",
                    DisplayName: "On-Device Local (llama.cpp)",
                    EndpointOrPath: localLlama.PrimaryModelDirectory,
                    IsAvailable: llamaAvailable,
                    Models: llamaModels),
                OllamaUri: ollamaUri,
                CapturedUtc: clock.GetUtcNow());

            _cached = snapshot;
            return snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    private Uri ResolveOllamaUri(string? overrideUrl)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl)
            && Uri.TryCreate(overrideUrl.Trim(), UriKind.Absolute, out var custom))
        {
            return custom;
        }

        return options?.Value.OllamaEndpoint ?? ollamaHttp.Http.BaseAddress ?? DefaultOllamaUri;
    }

    private async Task<(bool Available, ModelDescriptorDto[] Models)> ProbeOllamaAsync(Uri baseUri, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1200));
        try
        {
            var tagsUri = new Uri(baseUri, "api/tags");
            using var resp = await ollamaHttp.Http.GetAsync(tagsUri, timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return (false, []);
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            if (!doc.RootElement.TryGetProperty("models", out var modelsEl) || modelsEl.ValueKind != JsonValueKind.Array)
            {
                return (true, []);
            }

            var list = new List<(ModelDescriptorDto Dto, long Size)>();
            foreach (var item in modelsEl.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var nEl) ? nEl.GetString()?.Trim() : null;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var size = item.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var bytes) ? bytes : 0L;
                var digest = item.TryGetProperty("digest", out var digEl) ? digEl.GetString() : null;
                var paramSize = item.TryGetProperty("details", out var dEl)
                    && dEl.ValueKind == JsonValueKind.Object
                    && dEl.TryGetProperty("parameter_size", out var pEl)
                    ? pEl.GetString()
                    : null;

                var capabilities = await ProbeOllamaCapabilitiesAsync(baseUri, name, digest, ct).ConfigureAwait(false);

                var subtitleParts = new List<string>(3);
                if (!string.IsNullOrWhiteSpace(paramSize)) { subtitleParts.Add(paramSize); }
                if (size > 0) { subtitleParts.Add(FormatGb(size)); }
                subtitleParts.Add("Ollama Local");

                var tags = new List<string>(2 + capabilities.Length) { "Ollama" };
                if (!string.IsNullOrWhiteSpace(paramSize)) { tags.Add(paramSize); }
                foreach (var cap in capabilities)
                {
                    if (!tags.Contains(cap, StringComparer.OrdinalIgnoreCase)) { tags.Add(cap); }
                }

                list.Add((new ModelDescriptorDto(
                    ModelId: $"ollama/{name}",
                    DisplayName: name,
                    Subtitle: string.Join(" · ", subtitleParts),
                    IsLocal: true)
                {
                    Tags = [.. tags],
                    Capabilities = capabilities,
                }, size));
            }

            var ordered = list
                .OrderByDescending(static x => x.Size)
                .Select(static x => x.Dto)
                .ToArray();
            return (true, ordered);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException)
        {
            return (false, []);
        }
    }

    private async Task<string[]> ProbeOllamaCapabilitiesAsync(Uri baseUri, string modelName, string? digest, CancellationToken ct)
    {
        var cacheKey = string.IsNullOrWhiteSpace(digest) ? modelName : $"{modelName}@{digest}";
        if (_ollamaCapabilitiesCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        try
        {
            using var showCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            showCts.CancelAfter(TimeSpan.FromSeconds(2));
            using var ms = new MemoryStream();
            await using (var writer = new Utf8JsonWriter(ms))
            {
                writer.WriteStartObject();
                writer.WriteString("model", modelName);
                writer.WriteEndObject();
            }

            using var content = new ByteArrayContent(ms.ToArray());
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            using var resp = await ollamaHttp.Http.PostAsync(new Uri(baseUri, "api/show"), content, showCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return [];
            }

            var json = await resp.Content.ReadAsStringAsync(showCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("capabilities", out var capsEl) || capsEl.ValueKind != JsonValueKind.Array)
            {
                _ollamaCapabilitiesCache[cacheKey] = [];
                return [];
            }

            var caps = new List<string>();
            foreach (var c in capsEl.EnumerateArray())
            {
                if (c.ValueKind == JsonValueKind.String)
                {
                    var val = c.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        caps.Add(val);
                    }
                }
            }

            var arr = caps.ToArray();
            _ollamaCapabilitiesCache[cacheKey] = arr;
            return arr;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            return [];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }

    private static string FormatGb(long bytes)
        => bytes <= 0
            ? "Local"
            : $"{(bytes / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture)} GB";

    private static string FormatDisplayName(string alias)
    {
        var clean = alias.Replace(".Q4_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".Q5_K_M", "", StringComparison.OrdinalIgnoreCase)
            .Replace(".Q8_0", "", StringComparison.OrdinalIgnoreCase);
        return clean.Length > 0 ? clean : alias;
    }
}
