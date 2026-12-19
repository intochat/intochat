using System.Net;
using DigitalBrain.Capabilities.Http;
using PlaywrightSdk = Microsoft.Playwright;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

internal static class PlaywrightRouteForwarder
{
    private const int MaxRedirects = 8;
    private const int MaxResponseBytes = 8 * 1024 * 1024;

    public static bool TryParseHttpMethod(string raw, out HttpMethod method)
    {
        switch (raw.Trim().ToUpperInvariant())
        {
            case "GET": method = HttpMethod.Get; return true;
            case "POST": method = HttpMethod.Post; return true;
            case "PUT": method = HttpMethod.Put; return true;
            case "PATCH": method = HttpMethod.Patch; return true;
            case "DELETE": method = HttpMethod.Delete; return true;
            case "HEAD": method = HttpMethod.Head; return true;
            case "OPTIONS": method = HttpMethod.Options; return true;
            default: method = HttpMethod.Get; return false;
        }
    }

    public static async Task ForwardPublicRouteAsync(
        HttpClient http, PlaywrightSdk.IRoute route, Uri uri, HttpMethod method, BrowserActivityBudget budget, CancellationToken lifetime)
    {
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var request = BuildForwardedRequest(route, uri, method);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, lifetime).ConfigureAwait(false);
            if (Egress.IsRedirect(response.StatusCode))
            {
                uri = PublicBrowserNetwork.PublicUri((Egress.RedirectTarget(uri, response) ?? throw new InvalidOperationException("The redirect has no location.")).AbsoluteUri);
                await PublicBrowserNetwork.ResolvePublicAsync(uri.IdnHost, lifetime).ConfigureAwait(false);
                if (route.Request.IsNavigationRequest) { await FulfillRedirectNoticeAsync(route, uri).ConfigureAwait(false); return; }
                continue;
            }
            await FulfillResponseAsync(route, response, budget, lifetime).ConfigureAwait(false);
            return;
        }
        throw new InvalidOperationException("Redirect limit exceeded.");
    }

    private static HttpRequestMessage BuildForwardedRequest(PlaywrightSdk.IRoute route, Uri uri, HttpMethod method)
    {
        var request = new HttpRequestMessage(method, uri) { Content = route.Request.PostDataBuffer is { } data ? new ByteArrayContent(data) : null };
        foreach (var header in route.Request.Headers)
        {
            if (header.Key is "accept" or "accept-language" or "user-agent") { request.Headers.TryAddWithoutValidation(header.Key, header.Value); }
        }
        return request;
    }

    private static Task FulfillRedirectNoticeAsync(PlaywrightSdk.IRoute route, Uri uri)
    {
        var url = WebUtility.HtmlEncode(uri.AbsoluteUri);
        return route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = $"<!doctype html><title>Continue to website</title><p>This website redirects to <a href=\"{url}\">{url}</a>.</p>" });
    }

    private static async Task FulfillResponseAsync(PlaywrightSdk.IRoute route, HttpResponseMessage response, BrowserActivityBudget budget, CancellationToken lifetime)
    {
        if (response.Content.Headers.ContentLength > MaxResponseBytes || response.Content.Headers.ContentDisposition?.DispositionType.Equals("attachment", StringComparison.OrdinalIgnoreCase) == true)
        {
            throw new InvalidOperationException("Downloads and oversized resources are disabled.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(lifetime).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        while ((count = await stream.ReadAsync(buffer, lifetime).ConfigureAwait(false)) > 0)
        {
            if (body.Length + count > MaxResponseBytes || !budget.TryReceive(count)) { throw new InvalidOperationException("Browser response limit exceeded."); }
            body.Write(buffer, 0, count);
        }
        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(static header => !new[] { "content-length", "content-encoding", "transfer-encoding", "set-cookie", "refresh" }.Contains(header.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(static header => header.Key, static header => string.Join(", ", header.Value), StringComparer.OrdinalIgnoreCase);
        await route.FulfillAsync(new() { Status = (int)response.StatusCode, Headers = headers, BodyBytes = body.ToArray() }).ConfigureAwait(false);
    }
}
