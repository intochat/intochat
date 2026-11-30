using System.Net.Http.Headers;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;

namespace IntoChat.Muncly.Screens;

// Whether a site lets another origin frame it: X-Frame-Options DENY or SAMEORIGIN refuses, and so does a CSP frame-ancestors
// list that names neither "*" nor any scheme-wide source. IntoChat's origin is not the site's, so 'self' alone refuses too.
internal static class EmbedPolicy
{
    public const string HttpClientName = "muncly-embed";

    public static readonly TimeSpan CheckBudget = TimeSpan.FromSeconds(5);

    public static bool RefusesFraming(HttpResponseHeaders headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var frameOptions = headers.TryGetValues("X-Frame-Options", out var xfo) ? string.Join(",", xfo) : null;
        var csp = headers.TryGetValues("Content-Security-Policy", out var policies) ? string.Join(";", policies) : null;
        return RefusesFraming(frameOptions, csp);
    }

    public static bool RefusesFraming(string? frameOptions, string? contentSecurityPolicy)
    {
        if (!string.IsNullOrWhiteSpace(frameOptions))
        {
            var value = frameOptions.Trim();
            if (value.Contains("DENY", StringComparison.OrdinalIgnoreCase) || value.Contains("SAMEORIGIN", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (string.IsNullOrWhiteSpace(contentSecurityPolicy)) { return false; }

        foreach (var directive in contentSecurityPolicy.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = directive.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !string.Equals(parts[0], "frame-ancestors", StringComparison.OrdinalIgnoreCase)) { continue; }

            var sources = parts.Skip(1).ToArray();
            return !sources.Any(static s => s is "*" or "https:" or "http:");
        }

        return false;
    }

    // Asks the site once; a site that does not answer is not called blocked, so the frame still gets its chance.
    public static async Task<bool> CheckAsync(HttpClient client, string url, ILogger log, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(log);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CheckBudget);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token).ConfigureAwait(false);
            return RefusesFraming(response.Headers);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogSwallowed(error, $"Checking whether {url} allows framing; trying the frame.");
            return false;
        }
    }
}
