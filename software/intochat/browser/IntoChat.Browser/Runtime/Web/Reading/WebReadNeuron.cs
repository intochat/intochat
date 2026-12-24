using System.Runtime.CompilerServices;
using IntoChat.Capabilities.Http;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Web.Reading;

internal static class WebReadBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IWebRead>(
            "web.read",
            static (sp, id) => new WebReadNeuron(
                id,
                sp.GetService<IHttpClientFactory>(),
                sp.GetService<IEgress>(),
                sp.GetService<IOptions<WebModuleOptions>>(),
                sp.GetService<ILogger<WebReadNeuron>>()));
    }
}

[Neuron("web.read"), StatelessNeuron]
internal sealed class WebReadNeuron(
    NeuronId id,
    IHttpClientFactory? clients = null,
    IEgress? egress = null,
    IOptions<WebModuleOptions>? options = null,
    ILogger<WebReadNeuron>? logger = null) : INeuron, IWebRead
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WebReadNeuron>.Instance;

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public async Task<WebPage> Read(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        EnsureNotGoogleSearch(url);
        _ = _logger;
        var client = clients?.CreateClient(IntoChat.Browser.BrowserPackage.PublicHttpClientName) ?? (egress ?? Egress.PublicOnly).Client(IntoChat.Browser.BrowserPackage.PublicHttpClientName);
        var fetched = await new HostBoundHttp(client).GetPublic(url, CancellationToken.None).ConfigureAwait(true);
        EnsureNotGoogleSearch(fetched.FinalUrl);
        var (finalUrl, title, markdown) = ExtractPage(fetched);
        var maxChars = options?.Value.MaxMarkdownChars is > 0 ? options.Value.MaxMarkdownChars : 32_000;
        return new WebPage(finalUrl, title, Clip(markdown, maxChars));
    }

    private static (Uri Url, string Title, string Markdown) ExtractPage(FetchedText fetched)
    {
        var finalUrl = fetched.FinalUrl;
        var mediaType = (fetched.MediaType ?? "text/plain").Trim().ToLowerInvariant();
        if (mediaType is "text/html" or "application/xhtml+xml")
        {
            var (title, markdown) = HtmlMarkdown.Convert(fetched.Text, finalUrl);
            return (finalUrl, title, markdown);
        }
        if (mediaType is "text/plain" or "text/markdown") { return (finalUrl, string.Empty, fetched.Text); }
        if (mediaType == "application/json" || mediaType.EndsWith("+json", StringComparison.Ordinal))
        {
            return (finalUrl, string.Empty, "```json\n" + fetched.Text + "\n```");
        }
        throw new ArgumentException($"{finalUrl} is {fetched.MediaType ?? mediaType}; only HTML, text and JSON pages can be read.");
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

    private static string Clip(string text, int maxChars)
    {
        if (text.Length <= maxChars) { return text; }
        var cut = char.IsHighSurrogate(text[maxChars - 1]) ? maxChars - 1 : maxChars;
        return text[..cut] + $"\n[… clipped at {maxChars} characters]";
    }
}
