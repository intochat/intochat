using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Http;

public sealed partial record HttpProbeOutcome(bool Passed, int? StatusCode, string Detail, string? Body = null);

// Probes the kernel's own candidate host and operator-configured live endpoints, which are inward by design (loopback or the
// cluster), so the address is not vetted as public. The candidate runs model-written code, though, so the probe never follows a
// redirect: a 3xx is the answer (a GET passes on it), never a hop somewhere else.
public sealed partial class LiveHttpProber(
    IHttpClientFactory? httpClientFactory,
    HttpClient? fallbackClient,
    ILogger? logger = null)
{
    public const string HttpClientName = "live-http-prober";

    private static readonly TimeSpan DefaultGetTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DefaultPostTimeout = TimeSpan.FromSeconds(20);

    private readonly ILogger _logger = logger ?? NullLogger<LiveHttpProber>.Instance;

    public bool HasClient => httpClientFactory is not null || fallbackClient is not null;

    public Task<HttpProbeOutcome> GetAsync(string url, string label, TimeSpan? timeout = null, CancellationToken ct = default)
        => SendAsync(HttpMethod.Get, url, jsonPayload: null, label, timeout ?? DefaultGetTimeout, readBody: false, ct);

    public Task<HttpProbeOutcome> PostJsonAsync(string url, string jsonPayload, string label, TimeSpan? timeout = null, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, url, jsonPayload, label, timeout ?? DefaultPostTimeout, readBody: true, ct);

    public static void TallyStatus(int? statusCode, ref int count4xx, ref int count5xx)
    {
        if (statusCode is >= 400 and < 500) { count4xx++; }
        if (statusCode is >= 500) { count5xx++; }
    }

    private async Task<HttpProbeOutcome> SendAsync(
        HttpMethod method,
        string url,
        string? jsonPayload,
        string label,
        TimeSpan timeout,
        bool readBody,
        CancellationToken ct)
    {
        if (!HasClient)
        {
            return new HttpProbeOutcome(false, 503, $"No HttpClient or IHttpClientFactory configured for {label} at '{url}'; fail-closed policy refused.");
        }

        try
        {
            using var owned = httpClientFactory?.CreateClient(HttpClientName);
            owned?.Timeout = timeout;
            var client = owned ?? fallbackClient!;

            using var request = new HttpRequestMessage(method, new Uri(url));
            if (jsonPayload is not null)
            {
                request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            var body = readBody ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
            var passed = method == HttpMethod.Get ? code is >= 200 and < 400 : code is >= 200 and < 300;
            return new HttpProbeOutcome(passed, code, $"{method.Method} {url} -> HTTP {code}", body);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Live_HTTP_probe_failed_against(_logger, ex, label, url);
            return new HttpProbeOutcome(false, 503, $"Probe '{label}' failed for '{url}': {ex.Message}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live HTTP probe '{label}' failed against '{url}'.")]
    private static partial void Warn_Live_HTTP_probe_failed_against(ILogger logger, Exception exception, string label, string url);
}
