using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Sdk.AI;

public sealed record SparkClusterConfig(
    string? Endpoint,
    string? VoiceWsUrl,
    DateTimeOffset UpdatedUtc);

public sealed record SparkLanDiscoveryResult(
    Uri GatewayEndpoint,
    Uri? VoiceWsEndpoint,
    string? Summary);

/// <summary>
/// The stored address of a Spark cluster. The caller passes the resolved home folder;
/// <c>INTOCHAT_SPARK_STATE_FILE</c> names another file.
/// </summary>
public static class SparkClusterStore
{
    public const int DiscoveryPort = 41234;
    private static readonly byte[] DiscoveryProbeBytes = "INTOCHAT_SPARK_DISCOVER"u8.ToArray();

    public static bool IsIsolatedTestEnvironment(string homePath)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("INTOCHAT_DISABLE_LOCAL_DISCOVERY"), "1", StringComparison.Ordinal))
        {
            return true;
        }

        var overrideFile = Environment.GetEnvironmentVariable("INTOCHAT_SPARK_STATE_FILE");
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            return false;
        }

        var fullHome = Path.GetFullPath(homePath);
        var fullTemp = Path.GetFullPath(Path.GetTempPath());
        return fullHome.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveStateFilePath(string homePath)
    {
        var overrideFile = Environment.GetEnvironmentVariable("INTOCHAT_SPARK_STATE_FILE");
        if (!string.IsNullOrWhiteSpace(overrideFile))
        {
            return Path.GetFullPath(overrideFile);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(homePath);
        return Path.Combine(homePath, "spark-cluster.json");
    }

    public static SparkClusterConfig? TryRead(string homePath)
    {
        try
        {
            var path = ResolveStateFilePath(homePath);
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, AiContractsJson.Default.SparkClusterConfig);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string homePath, Uri? endpoint, Uri? voiceWsEndpoint = null, TimeProvider? clock = null)
    {
        try
        {
            var path = ResolveStateFilePath(homePath);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var normalizedEndpoint = endpoint?.ToString().TrimEnd('/');
            var effectiveVoice = voiceWsEndpoint ?? DeriveVoiceWsUri(endpoint);
            var config = new SparkClusterConfig(
                normalizedEndpoint,
                effectiveVoice?.ToString(),
                (clock ?? TimeProvider.System).GetUtcNow());

            var json = JsonSerializer.Serialize(config, AiContractsJson.Default.SparkClusterConfig);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
        }
    }

    public static Uri? TryResolveStoredEndpoint(string homePath)
    {
        var stored = TryRead(homePath)?.Endpoint;
        return !string.IsNullOrWhiteSpace(stored) && Uri.TryCreate(stored, UriKind.Absolute, out var uri)
            ? uri
            : null;
    }

    public static Uri? TryResolveVoiceWsUri(string homePath, Uri? fallbackEndpoint = null)
    {
        var cfg = TryRead(homePath);
        if (!string.IsNullOrWhiteSpace(cfg?.VoiceWsUrl) && Uri.TryCreate(cfg.VoiceWsUrl, UriKind.Absolute, out var saved))
        {
            return saved;
        }

        if (!string.IsNullOrWhiteSpace(cfg?.Endpoint) && Uri.TryCreate(cfg.Endpoint, UriKind.Absolute, out var storedEp))
        {
            return DeriveVoiceWsUri(storedEp);
        }

        return DeriveVoiceWsUri(fallbackEndpoint);
    }

    public static Uri? DeriveVoiceWsUri(Uri? httpEndpoint)
    {
        if (httpEndpoint is null || !httpEndpoint.IsAbsoluteUri)
        {
            return null;
        }

        if (httpEndpoint.Scheme is "ws" or "wss")
        {
            return httpEndpoint;
        }

        var scheme = string.Equals(httpEndpoint.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        var builder = new UriBuilder(httpEndpoint)
        {
            Scheme = scheme,
            Path = "/v1/voice/ws",
            Query = string.Empty,
            Fragment = string.Empty,
        };
        return builder.Uri;
    }

    public static async Task<SparkLanDiscoveryResult?> DiscoverLanAsync(
        string homePath,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        if (IsIsolatedTestEnvironment(homePath))
        {
            return null;
        }

        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.EnableBroadcast = true;
            await udp.SendAsync(DiscoveryProbeBytes, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort), ct).ConfigureAwait(false);

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            waitCts.CancelAfter(timeout ?? TimeSpan.FromMilliseconds(650));

            var recv = await udp.ReceiveAsync(waitCts.Token).ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(recv.Buffer);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            var gwRaw = root.TryGetProperty("gateway_url", out var gwProp) && gwProp.ValueKind == JsonValueKind.String
                ? gwProp.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(gwRaw) || !Uri.TryCreate(gwRaw, UriKind.Absolute, out var gwUri))
            {
                return null;
            }

            Uri? wsUri = null;
            if (root.TryGetProperty("voice_ws_url", out var wsProp) && wsProp.ValueKind == JsonValueKind.String)
            {
                Uri.TryCreate(wsProp.GetString(), UriKind.Absolute, out wsUri);
            }

            var summary = root.TryGetProperty("summary", out var sumProp) && sumProp.ValueKind == JsonValueKind.String
                ? sumProp.GetString()
                : null;

            return new SparkLanDiscoveryResult(gwUri, wsUri ?? DeriveVoiceWsUri(gwUri), summary);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is SocketException or IOException or JsonException or FormatException)
        {
            return null;
        }
    }
}
