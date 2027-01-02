using System.Net;
using System.Text.Json;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices.Voice;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Software.Perception.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Perception.Internal;

/// <summary>
/// Full-duplex voice-to-voice backend backed by NVIDIA PersonaPlex 7B (<c>moshi.server</c>)
/// over private LAN / Tailscale HTTP+WebSocket, with short-TTL health caching via <see cref="TimeProvider"/>.
/// </summary>
internal sealed class PersonaPlexVoiceBackend(
    IOptions<PerceptionOptions> options,
    IEgress egress,
    IOwnerVoicePreemptionHook preemptionHook,
    SovereignHome home,
    TimeProvider? timeProvider = null)
{
    public const string HttpClientName = "IntoChat.Perception.PersonaPlex";
    private static readonly TimeSpan ProbeTtl = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _probeLock = new(1, 1);
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private bool _cachedHealthy;
    private Uri? _cachedEndpoint;

    public Uri? Endpoint => options.Value.PersonaPlexEndpoint ?? SparkClusterStore.TryResolveVoiceWsUri(home.RootPath);

    public async Task<bool> IsHealthyAsync(CancellationToken ct = default)
    {
        var endpoint = Endpoint;
        if (endpoint is null)
        {
            return false;
        }

        var now = _timeProvider.GetUtcNow();
        if (_cachedEndpoint == endpoint && now - _cachedAt < ProbeTtl)
        {
            return _cachedHealthy;
        }

        await _probeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            now = _timeProvider.GetUtcNow();
            if (_cachedEndpoint == endpoint && now - _cachedAt < ProbeTtl)
            {
                return _cachedHealthy;
            }

            var healthy = await ProbeAsync(endpoint, ct).ConfigureAwait(false);
            _cachedEndpoint = endpoint;
            _cachedHealthy = healthy;
            _cachedAt = _timeProvider.GetUtcNow();
            return healthy;
        }
        finally
        {
            _probeLock.Release();
        }
    }

    public async Task<VoiceSessionHandle?> TryOpenSessionAsync(VoiceSessionConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var endpoint = Endpoint;
        if (endpoint is null)
        {
            return null;
        }

        var forcePersonaPlex = string.Equals(config.PreferredBackend, "personaplex", StringComparison.OrdinalIgnoreCase);
        var healthy = await IsHealthyAsync(ct).ConfigureAwait(false);
        if (!healthy && !forcePersonaPlex)
        {
            return null;
        }

        preemptionHook.RenewSession(config.SessionId);
        var wsUri = ToWebSocketUri(endpoint);
        return new VoiceSessionHandle(
            config.SessionId,
            "NVIDIA PersonaPlex 7B (Full-Duplex)",
            Ready: healthy,
            EndpointUrl: wsUri.ToString());
    }

    private async Task<bool> ProbeAsync(Uri endpoint, CancellationToken ct)
    {
        var http = egress.Client(HttpClientName);
        var httpEndpoint = EnsureHttpScheme(endpoint);

        // If configured with the Spark gateway WS bridge (/v1/voice/ws), probe gateway /cluster/health directly.
        if (httpEndpoint.AbsolutePath.Contains("/v1/voice/ws", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var healthUri = new Uri(httpEndpoint, "/cluster/health");
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(2));
                using var response = await http.GetAsync(healthUri, probeCts.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(probeCts.Token).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    if (doc.RootElement.TryGetProperty("backends", out var backends)
                        && backends.TryGetProperty("personaplex-7b", out var ppProp)
                        && ppProp.ValueKind == JsonValueKind.True)
                    {
                        return true;
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or UriFormatException)
            {
            }

            return false;
        }

        foreach (var path in new[] { "/health", "/" })
        {
            try
            {
                var target = new Uri(httpEndpoint, path);
                using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                probeCts.CancelAfter(TimeSpan.FromSeconds(2));
                using var response = await http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, probeCts.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.UpgradeRequired)
                {
                    return true;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
            }
            catch (HttpRequestException)
            {
            }
            catch (UriFormatException)
            {
            }
        }

        return false;
    }

    private static Uri EnsureHttpScheme(Uri endpoint)
    {
        if (endpoint.Scheme.Equals("ws", StringComparison.OrdinalIgnoreCase))
        {
            return new UriBuilder(endpoint) { Scheme = "http" }.Uri;
        }

        if (endpoint.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase))
        {
            return new UriBuilder(endpoint) { Scheme = "https" }.Uri;
        }

        return endpoint;
    }

    internal static Uri ToWebSocketUri(Uri endpoint)
    {
        var builder = new UriBuilder(endpoint);
        if (builder.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
        {
            builder.Scheme = "ws";
        }
        else if (builder.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            builder.Scheme = "wss";
        }

        return builder.Uri;
    }
}
