using IntoChat.OS.Capabilities.Connections.Integrations;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using IntoChat.OS.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Web.Search;

[Neuron("web.search"), StatelessNeuron]
internal sealed partial class WebSearchNeuron(
    IHttpClientFactory? clients = null,
    IEgress? egress = null,
    IOptions<WebModuleOptions>? options = null,
    IBrainProviderKeys? brainKeys = null,
    IModuleIntegrations<IntoChat.OS.Modules.Plugins.PluginsModule>? integrations = null,
    IEnumerable<ISearchAdapter>? adapters = null,
    IEnumerable<SearchAdapterRegistration>? adapterRegistrations = null,
    ILogger<WebSearchNeuron>? logger = null) : Neuron, IWebSearch
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WebSearchNeuron>.Instance;
    private IUserSettings UserSettings => Brain.Get<IUserSettings>(IUserSettings.DefaultKey);
    internal const string ProviderVariable = "web.search.provider";
    internal const string SearxngUrlVariable = "web.search.searxng-url";

    internal static HttpClient CreateClient(IHttpClientFactory? clients, IEgress? egress = null)
        => clients?.CreateClient(WebHosting.SearchHttpClientName) ?? (egress ?? Egress.PublicOnly).Client(WebHosting.SearchHttpClientName);

    public async Task<SearchProvider> Provider()
    {
        var (provider, _) = await ResolveConfigurationAsync().ConfigureAwait(true);
        return provider;
    }

    public async Task<WebResult[]> Search(string query, int count = 8)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var clamped = Math.Clamp(count, 1, 20);
        var (provider, searxngUrl) = await ResolveConfigurationAsync().ConfigureAwait(true);
        return provider switch
        {
            SearchProvider.Off => throw new InvalidOperationException("Web search is off. Choose a provider in Settings → AI → Web & tools."),
            SearchProvider.Native => throw new InvalidOperationException("Web search is off for tool calls because the chat model searches by itself. Choose a provider in Settings → AI → Web & tools."),
            _ => await ResolveAdapter(provider, searxngUrl).Search(query, clamped, CancellationToken.None).ConfigureAwait(true),
        };
    }

    private ISearchAdapter ResolveAdapter(SearchProvider provider, Uri? searxngUrl)
    {
        if (adapters?.FirstOrDefault(a => a.Provider == provider) is { } direct) { return direct; }
        var context = new SearchAdapterContext(searxngUrl, ResolveKeyAsync);
        var registration = adapterRegistrations?.FirstOrDefault(r => r.Provider == provider) ?? DefaultRegistration(provider);
        return registration is not null
            ? registration.Create(context)
            : throw new InvalidOperationException("Web search is off. Choose a provider in Settings → AI → Web & tools.");
    }

    private SearchAdapterRegistration? DefaultRegistration(SearchProvider provider) => provider switch
    {
        SearchProvider.Free => new FreeWebSearchRegistration(clients, egress),
        SearchProvider.Searxng => new SearxngSearchRegistration(clients, egress),
        SearchProvider.Brave => new BraveSearchRegistration(clients, egress),
        SearchProvider.Tavily => new TavilySearchRegistration(clients, egress),
        _ => null,
    };

    private async Task<(SearchProvider Provider, Uri? SearxngUrl)> ResolveConfigurationAsync()
    {
        var configured = options?.Value;
        var provider = configured?.Provider ?? SearchProvider.Free;
        var searxngUrl = configured?.SearxngUrl;
        try
        {
            var settings = await UserSettings.Read().ConfigureAwait(true);
            ApplySettingsOverrides(settings, ref provider, ref searxngUrl);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            WarnSettingsReadFailed(_logger, error);
        }
        return (provider, searxngUrl);
    }

    private static void ApplySettingsOverrides(UserSettingsState? settings, ref SearchProvider provider, ref Uri? searxngUrl)
    {
        if (settings?.Variables is not { Length: > 0 }) { return; }
        foreach (var entry in settings.Variables)
        {
            if (string.Equals(entry.Key, ProviderVariable, StringComparison.Ordinal)
                && Enum.TryParse<SearchProvider>(entry.Value?.Trim(), ignoreCase: true, out var overrideProvider)
                && Enum.IsDefined(overrideProvider))
            {
                provider = overrideProvider;
            }
            else if (string.Equals(entry.Key, SearxngUrlVariable, StringComparison.Ordinal)
                && entry.Value is not null
                && HttpsEndpoint.TryParseHttp(entry.Value, out var parsedUrl))
            {
                searxngUrl = parsedUrl;
            }
        }
    }

    private async Task<string?> ResolveKeyAsync(string integrationId, CancellationToken ct)
    {
        if (await TryReleaseBrainKeyAsync(integrationId, ct).ConfigureAwait(true) is { } brainKey) { return brainKey; }
        return await TryReleaseDeploymentKeyAsync(integrationId, ct).ConfigureAwait(true);
    }

    private async Task<string?> TryReleaseBrainKeyAsync(string integrationId, CancellationToken ct)
    {
        if (brainKeys is null) { return null; }
        try
        {
            var brainKey = await brainKeys.Release(Id.Brain.Value, integrationId, ct).ConfigureAwait(true);
            return !string.IsNullOrWhiteSpace(brainKey) ? brainKey : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogBrainKeyReleaseFailed(_logger, error, integrationId);
            return null;
        }
    }

    private async Task<string?> TryReleaseDeploymentKeyAsync(string integrationId, CancellationToken ct)
    {
        if (integrations is null) { return null; }
        try
        {
            var handle = integrations.Get(integrationId);
            var snapshot = await handle.ReadAsync(ct).ConfigureAwait(true);
            if (snapshot.Status != IntegrationStatus.Ready) { return null; }
            var released = await handle.ReleaseAsync(ct).ConfigureAwait(true);
            return released.Values.TryGetValue(WebIntegrations.ApiKeyField, out var key) && !string.IsNullOrWhiteSpace(key) ? key : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogDeploymentKeyReleaseFailed(_logger, error, integrationId);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing brain key for web search integration '{IntegrationId}'")]
    private static partial void LogBrainKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing deployment key for web search integration '{IntegrationId}'")]
    private static partial void LogDeploymentKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading user settings variables for web search failed; falling back to module options.")]
    private static partial void WarnSettingsReadFailed(ILogger logger, Exception exception);
}
