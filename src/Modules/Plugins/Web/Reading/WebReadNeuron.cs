using DigitalBrain;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.Microsoft.Playwright;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Web.Reading;

[Neuron("web.read"), StatelessNeuron]
internal sealed partial class WebReadNeuron(
    IHttpClientFactory? clients = null,
    IEgress? egress = null,
    IOptions<WebModuleOptions>? options = null,
    ILogger<WebReadNeuron>? logger = null) : Neuron, IWebRead
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WebReadNeuron>.Instance;
    private IPlaywright Browser => Brain.Get<IPlaywright>("web/browser");
    private const int MinLettersBeforeBrowserFallback = 400;

    public async Task<WebPage> Read(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        EnsureNotGoogleSearch(url);
        var client = clients?.CreateClient(WebModule.PublicHttpClientName) ?? (egress ?? Egress.PublicOnly).Client(WebModule.PublicHttpClientName);
        var fetched = await new HostBoundHttp(client).GetPublic(url, CancellationToken.None).ConfigureAwait(true);
        EnsureNotGoogleSearch(fetched.FinalUrl);
        var (finalUrl, title, markdown) = await ExtractPageAsync(fetched).ConfigureAwait(true);
        var maxChars = options?.Value.MaxMarkdownChars is > 0 ? options.Value.MaxMarkdownChars : 32_000;
        return new WebPage(finalUrl, title, UntrustedText.Fence(finalUrl, Clip(markdown, maxChars)));
    }

    private async Task<(Uri Url, string Title, string Markdown)> ExtractPageAsync(FetchedText fetched)
    {
        var finalUrl = fetched.FinalUrl;
        var mediaType = (fetched.MediaType ?? "text/plain").Trim().ToLowerInvariant();
        if (mediaType is "text/html" or "application/xhtml+xml")
        {
            var (title, markdown) = HtmlMarkdown.Convert(fetched.Text, finalUrl);
            if (CountLetters(markdown) < MinLettersBeforeBrowserFallback && fetched.Text.Contains("<script", StringComparison.OrdinalIgnoreCase))
            {
                return await TryPlaywrightFallback(finalUrl, title, markdown).ConfigureAwait(true);
            }
            return (finalUrl, title, markdown);
        }
        if (mediaType is "text/plain" or "text/markdown") { return (finalUrl, string.Empty, fetched.Text); }
        if (mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal))
        {
            return (finalUrl, string.Empty, "```json\n" + fetched.Text + "\n```");
        }
        throw new ArgumentException($"{finalUrl} is {fetched.MediaType ?? mediaType}; only HTML, text and JSON pages can be read.");
    }

    private async Task<(Uri Url, string Title, string Markdown)> TryPlaywrightFallback(Uri url, string title, string markdown)
    {
        try
        {
            var browser = Browser;
            await browser.Start().ConfigureAwait(true);
            var observed = await browser.Navigate(url.AbsoluteUri).ConfigureAwait(true);
            var resolvedUrl = Uri.TryCreate(observed.Url, UriKind.Absolute, out var parsed) ? parsed : url;
            EnsureNotGoogleSearch(resolvedUrl);
            return (resolvedUrl, !string.IsNullOrWhiteSpace(observed.Title) ? observed.Title : title, !string.IsNullOrWhiteSpace(observed.Text) ? observed.Text : markdown);
        }
        catch (ArgumentException) { throw; }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnPlaywrightFallbackFailed(_logger, error);
            return (url, title, markdown);
        }
    }

    internal static bool IsGoogleSearchUrl(Uri url)
    {
        if (!url.IsAbsoluteUri) { return false; }
        var path = url.AbsolutePath;
        if (!path.Equals("/search", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("/search/", StringComparison.OrdinalIgnoreCase)) { return false; }
        var host = StripGoogleSubdomain(url.IdnHost.TrimEnd('.').ToLowerInvariant());
        if (!host.StartsWith("google.", StringComparison.Ordinal)) { return false; }
        var tld = host["google.".Length..];
        if (tld.Length == 0 || tld.StartsWith('.') || tld.EndsWith('.')) { return false; }
        var labels = tld.Split('.');
        return labels.Length == 1 || (labels.Length == 2 && labels[0] is "co" or "com" or "org" or "net" or "ne" or "or" or "ac");
    }

    private static string StripGoogleSubdomain(string host)
    {
        if (host.StartsWith("www.", StringComparison.Ordinal)) { return host[4..]; }
        if (host.StartsWith("m.", StringComparison.Ordinal)) { return host[2..]; }
        return host.StartsWith("encrypted.", StringComparison.Ordinal) ? host[10..] : host;
    }

    private static void EnsureNotGoogleSearch(Uri url)
    {
        if (IsGoogleSearchUrl(url)) { throw new ArgumentException("Google search pages cannot be read; use web search instead.", nameof(url)); }
    }

    private static int CountLetters(string text)
    {
        var count = 0;
        foreach (var c in text) { if (char.IsLetter(c)) { count++; } }
        return count;
    }

    private static string Clip(string text, int maxChars)
    {
        if (text.Length <= maxChars) { return text; }
        var cut = char.IsHighSurrogate(text[maxChars - 1]) ? maxChars - 1 : maxChars;
        return text[..cut] + $"\n[… clipped at {maxChars} characters]";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Playwright fallback failed during web.read; returning HTTP Markdown")]
    private static partial void WarnPlaywrightFallbackFailed(ILogger logger, Exception exception);
}
