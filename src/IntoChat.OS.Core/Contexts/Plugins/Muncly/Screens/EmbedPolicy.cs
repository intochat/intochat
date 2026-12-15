using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Logging;

namespace IntoChat.Muncly.Screens;

// Whether a site lets another origin frame it: X-Frame-Options DENY or SAMEORIGIN refuses, and so does a CSP frame-ancestors
// list that names neither "*" nor any scheme-wide source. IntoChat's origin is not the site's, so 'self' alone refuses too.
internal static partial class EmbedPolicy
{
    public const string HttpClientName = "muncly-embed";

    public const int MaxRedirects = 5;

    public static readonly TimeSpan CheckBudget = TimeSpan.FromSeconds(5);

    // The person names the address, so the kernel's own request must not reach its network: the client is a loopback-allowed
    // egress client (MunclyModule), so it never follows a redirect itself, never goes through a proxy, and every connection is
    // vetted at connect time, which also defeats DNS rebinding. Loopback only when the kernel runs on the person's own machine.
    public static readonly EgressPolicy Reach = EgressPolicy.LoopbackAllowed;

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
            return await Egress.Follow(client, target, static hop => HttpHosts.IsAllowedEndpoint(hop, requireHttps: true), MaxRedirects,
                static (_, response) => Task.FromResult(RefusesFraming(response.Headers)), budget.Token).ConfigureAwait(false);
        }
        // A redirect hop the rules refuse, past the limit, or with no location.
        catch (Exception error) when (error is HostNotAllowedException || error is HttpRequestException { StatusCode: { } status } && Egress.IsRedirect(status))
        {
            log.LogDebug("Checking whether {Url} allows framing: a redirect leads where the kernel may not follow; opening it externally.", url);
            return true;
        }
        catch (Exception error) when (IsRefusal(error))
        {
            log.LogDebug("Checking whether {Url} allows framing: its host resolves to an address the kernel may not call; opening it externally.", url);
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Warn_Checking_whether_allows_framing_tryi(log, error, url);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking whether {url} allows framing; trying the frame.")]
    private static partial void Warn_Checking_whether_allows_framing_tryi(ILogger logger, Exception exception, string url);
}
