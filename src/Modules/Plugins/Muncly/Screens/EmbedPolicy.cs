using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http.Headers;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;

namespace IntoChat.Muncly.Screens;

// Whether a site lets another origin frame it: X-Frame-Options DENY or SAMEORIGIN refuses, and so does a CSP frame-ancestors
// list that names neither "*" nor any scheme-wide source. IntoChat's origin is not the site's, so 'self' alone refuses too.
internal static class EmbedPolicy
{
    public const string HttpClientName = "muncly-embed";

    public const int MaxRedirects = 5;

    public static readonly TimeSpan CheckBudget = TimeSpan.FromSeconds(5);

    // The person names the address, so the kernel's own request must not reach its network: the client never follows a
    // redirect itself and never goes through a proxy, and every connection is vetted at connect time (VettedConnect), which
    // also defeats DNS rebinding. Loopback only when the kernel runs on the person's own machine.
    public static SocketsHttpHandler Handler(VettedConnect.Resolver resolve, bool allowLoopback)
        => new() { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = new VettedConnect(resolve, allowLoopback).Connect };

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

    // Asks the site, following at most MaxRedirects redirects, each vetted like the first address. An address the outbound
    // rules refuse (not https, credentials, a private, link-local or metadata address, or loopback on a hosted kernel) is called
    // blocked, so Muncly offers to open it externally; a site that only fails to answer is not, so the frame still gets its chance.
    public static async Task<bool> CheckAsync(HttpClient client, string url, ILogger log, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(log);
        if (!IsAllowed(url, out var target))
        {
            log.LogDebug("Not checking whether {Url} allows framing: the address is not one the kernel may call; opening it externally.", url);
            return true;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(CheckBudget);
        try
        {
            for (var hop = 0; ; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, target);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token).ConfigureAwait(false);
                if (!IsRedirect(response.StatusCode))
                {
                    return RefusesFraming(response.Headers);
                }

                // Resolved from the text against the address asked: on Unix a bare "/path" parses as an absolute file URI.
                var location = response.Headers.Location;
                var next = location is null || !Uri.TryCreate(target, location.OriginalString, out var resolved) ? null : resolved;
                if (hop >= MaxRedirects || next is null || !HttpHosts.IsAllowedEndpoint(next, requireHttps: true))
                {
                    log.LogDebug("Checking whether {Url} allows framing: a redirect leads where the kernel may not follow; opening it externally.", url);
                    return true;
                }

                target = next;
            }
        }
        catch (Exception error) when (IsRefusal(error))
        {
            log.LogDebug("Checking whether {Url} allows framing: its host resolves to an address the kernel may not call; opening it externally.", url);
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogSwallowed(error, $"Checking whether {url} allows framing; trying the frame.");
            return false;
        }
    }

    private static bool IsAllowed(string url, [NotNullWhen(true)] out Uri? target)
    {
        target = null;
        return !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out target)
            && HttpHosts.IsAllowedEndpoint(target, requireHttps: true);
    }

    private static bool IsRedirect(HttpStatusCode status)
        => status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    // The connect-time guard refuses by throwing HostNotAllowedException, which the handler wraps.
    private static bool IsRefusal(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is HostNotAllowedException)
            {
                return true;
            }
        }

        return false;
    }
}
