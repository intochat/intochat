using System.Diagnostics.CodeAnalysis;
using System.Net.Http.Headers;
using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Logging;

namespace IntoChat.Muncly.Screens;

internal static partial class EmbedPolicy
{
    public const string HttpClientName = "muncly-embed";
    public const int MaxRedirects = 5;
    public static readonly TimeSpan CheckBudget = TimeSpan.FromSeconds(5);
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
            if (value.Contains("DENY", StringComparison.OrdinalIgnoreCase) || value.Contains("SAMEORIGIN", StringComparison.OrdinalIgnoreCase)) { return true; }
        }

        if (string.IsNullOrWhiteSpace(contentSecurityPolicy)) { return false; }
        foreach (var directive in contentSecurityPolicy.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = directive.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !string.Equals(parts[0], "frame-ancestors", StringComparison.OrdinalIgnoreCase)) { continue; }
            return !parts.Skip(1).Any(static s => s is "*" or "https:" or "http:");
        }

        return false;
    }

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
            return await Egress.Follow(client, target, static hop => HttpHosts.IsAllowedEndpoint(hop, requireHttps: true), MaxRedirects, static (_, response) => Task.FromResult(RefusesFraming(response.Headers)), budget.Token).ConfigureAwait(false);
        }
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
            WarnFramingCheckFailed(log, error, url);
            return false;
        }
    }

    private static bool IsAllowed(string url, [NotNullWhen(true)] out Uri? target)
    {
        target = null;
        return !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url.Trim(), UriKind.Absolute, out target) && HttpHosts.IsAllowedEndpoint(target, requireHttps: true);
    }

    private static bool IsRefusal(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is HostNotAllowedException) { return true; }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Checking whether {url} allows framing; trying the frame.")]
    private static partial void WarnFramingCheckFailed(ILogger logger, Exception exception, string url);
}
