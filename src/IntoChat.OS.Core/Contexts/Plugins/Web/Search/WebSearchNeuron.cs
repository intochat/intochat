using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Web.Search;

[Neuron("web.search"), StatelessNeuron]
internal sealed partial class WebSearchNeuron(
    IHttpClientFactory? clients = null,
    IOptions<WebModuleOptions>? options = null,
    IBrainProviderKeys? brainKeys = null,
    IModuleIntegrations<WebModule>? integrations = null,
    IEnumerable<ISearchAdapter>? adapters = null,
    IEnumerable<SearchAdapterRegistration>? adapterRegistrations = null,
    ILogger<WebSearchNeuron>? logger = null) : Neuron, IWebSearch
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WebSearchNeuron>.Instance;
    private IUserSettings UserSettings => Brain.Get<IUserSettings>(IUserSettings.DefaultKey);
    internal const string ProviderVariable = "web.search.provider";
    internal const string SearxngUrlVariable = "web.search.searxng-url";

    private static readonly HttpClient FallbackClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    internal static HttpClient CreateClient(IHttpClientFactory? clients)
        => clients?.CreateClient(WebModule.SearchHttpClientName) ?? FallbackClient;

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

        switch (provider)
        {
            case SearchProvider.Off:
                throw new InvalidOperationException("Web search is off. Choose a provider in Settings → AI → Web & tools.");

            case SearchProvider.Native:
                throw new InvalidOperationException("Web search is off for tool calls because the chat model searches by itself. Choose a provider in Settings → AI → Web & tools.");

            default:
                var adapter = ResolveAdapter(provider, searxngUrl);
                return await adapter.Search(query, clamped, CancellationToken.None).ConfigureAwait(true);
        }
    }

    private ISearchAdapter ResolveAdapter(SearchProvider provider, Uri? searxngUrl)
    {
        var direct = adapters?.FirstOrDefault(a => a.Provider == provider);
        if (direct is not null)
        {
            return direct;
        }

        var context = new SearchAdapterContext(searxngUrl, ResolveKeyAsync);
        var registration = adapterRegistrations?.FirstOrDefault(r => r.Provider == provider)
            ?? DefaultRegistration(provider);
        if (registration is not null)
        {
            return registration.Create(context);
        }

        throw new InvalidOperationException("Web search is off. Choose a provider in Settings → AI → Web & tools.");
    }

    private SearchAdapterRegistration? DefaultRegistration(SearchProvider provider) => provider switch
    {
        SearchProvider.Free => new FreeWebSearchRegistration(clients),
        SearchProvider.Searxng => new SearxngSearchRegistration(clients),
        SearchProvider.Brave => new BraveSearchRegistration(clients),
        SearchProvider.Tavily => new TavilySearchRegistration(clients),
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
            if (settings?.Variables is { Length: > 0 })
            {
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
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_reading_user_settings_variables_for_(_logger, error);
        }

        return (provider, searxngUrl);
    }

    private async Task<string?> ResolveKeyAsync(string integrationId, CancellationToken ct)
    {
        if (brainKeys is not null)
        {
            try
            {
                var brainKey = await brainKeys.Release(Id.Brain.Value, integrationId, ct).ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(brainKey))
                {
                    return brainKey;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogBrainKeyReleaseFailed(_logger, error, integrationId);
            }
        }

        if (integrations is not null)
        {
            try
            {
                var handle = integrations.Get(integrationId);
                var snapshot = await handle.ReadAsync(ct).ConfigureAwait(true);
                if (snapshot.Status == IntegrationStatus.Ready)
                {
                    var released = await handle.ReleaseAsync(ct).ConfigureAwait(true);
                    if (released.Values.TryGetValue(WebIntegrations.ApiKeyField, out var key) && !string.IsNullOrWhiteSpace(key))
                    {
                        return key;
                    }
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogDeploymentKeyReleaseFailed(_logger, error, integrationId);
            }
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing brain key for web search integration '{IntegrationId}'")]
    private static partial void LogBrainKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing deployment key for web search integration '{IntegrationId}'")]
    private static partial void LogDeploymentKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "reading user settings variables for web search; falling back to module options")]
    private static partial void Warn_reading_user_settings_variables_for_(ILogger logger, Exception exception);
}
