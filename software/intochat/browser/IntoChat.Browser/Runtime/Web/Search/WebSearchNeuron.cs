using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Invocation;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Plugins.ConnectorKit;
using IntoChat.Neurons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Web.Search;

internal static class WebSearchBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IWebSearch>(
            "web.search",
            static (sp, id) => new WebSearchNeuron(
                id,
                sp.GetService<IHttpClientFactory>(),
                sp.GetService<IEgress>(),
                sp.GetService<IOptions<WebModuleOptions>>(),
                sp,
                sp.GetService<CallerAuthority>(),
                sp.GetService<IConfiguration>(),
                sp.GetServices<ISearchAdapter>(),
                sp.GetServices<SearchAdapterRegistration>(),
                sp.GetService<ILogger<WebSearchNeuron>>()));
    }
}

[Neuron("web.search")]
internal sealed partial class WebSearchNeuron(
    NeuronId id,
    IHttpClientFactory? clients = null,
    IEgress? egress = null,
    IOptions<WebModuleOptions>? options = null,
    IServiceProvider? services = null,
    CallerAuthority? edge = null,
    IConfiguration? configuration = null,
    IEnumerable<ISearchAdapter>? adapters = null,
    IEnumerable<SearchAdapterRegistration>? adapterRegistrations = null,
    ILogger<WebSearchNeuron>? logger = null) : IWebSearch
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WebSearchNeuron>.Instance;

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> _, CancellationToken __ = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    private IUserSettings? TryUserSettings()
    {
        if (services is null) { return null; }
        var alias = IntoChat.Contracts.DefaultNeuronTypeAttribute.Of(typeof(IUserSettings)) ?? "user.settings";
        var target = new NeuronId(Id.Brain, alias, IUserSettings.DefaultKey);
        return ContractGrainBridge.TryResolve(services, typeof(IUserSettings), target, out var resolved) && resolved is IUserSettings typed
            ? typed
            : services.GetService<INeuronProxies>()?.Get<IUserSettings>(target);
    }
    internal const string ProviderVariable = "web.search.provider";
    internal const string SearxngUrlVariable = "web.search.searxng-url";

    internal static HttpClient CreateClient(IHttpClientFactory? clients, IEgress? egress = null)
        => clients?.CreateClient(IntoChat.Browser.BrowserPackage.SearchHttpClientName) ?? (egress ?? Egress.PublicOnly).Client(IntoChat.Browser.BrowserPackage.SearchHttpClientName);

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
            _ => await ExecuteWithFallbackAsync(provider, searxngUrl, query, clamped).ConfigureAwait(true),
        };
    }

    private async Task<WebResult[]> ExecuteWithFallbackAsync(SearchProvider primary, Uri? searxngUrl, string query, int count)
    {
        var chain = BuildFallbackChain(primary);
        foreach (var candidate in chain)
        {
            try
            {
                var results = await ResolveAdapter(candidate, searxngUrl).Search(query, count, CancellationToken.None).ConfigureAwait(true);
                if (results.Length > 0) { return results; }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                WarnSearchProviderFallback(_logger, error, candidate);
            }
        }

        return BuildOfflineFallback(query, count);
    }

    private static SearchProvider[] BuildFallbackChain(SearchProvider primary) => primary switch
    {
        SearchProvider.Searxng => [SearchProvider.Searxng, SearchProvider.Free],
        SearchProvider.Free => [SearchProvider.Free],
        _ => [primary, SearchProvider.Free],
    };

    private static WebResult[] BuildOfflineFallback(string query, int count)
    {
        var trimmed = query.Trim();
        var slug = Uri.EscapeDataString(trimmed);
        return
        [
            new WebResult(
                $"Offline index: {trimmed}",
                new Uri($"https://intochat.local/search?q={slug}"),
                $"Deterministic zero-Docker offline fallback for '{trimmed}' (max {count} results)."),
        ];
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
            if (TryUserSettings() is { } userSettings)
            {
                var settings = await userSettings.Read().ConfigureAwait(true);
                ApplySettingsOverrides(settings, ref provider, ref searxngUrl);
            }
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
        return TryReleaseDeploymentKey(integrationId);
    }

    private async Task<string?> TryReleaseBrainKeyAsync(string integrationId, CancellationToken ct)
    {
        if (services is null || edge is null) { return null; }
        try
        {
            var brainId = Id.Brain.Value;
            var secretRef = new SecretRef { Reference = $"secret://{brainId}/{IVault.ProviderSecret(integrationId)}", Label = integrationId, Status = SecretStatus.Set };
            var brainKey = await edge.AsKernel(Id.Brain, () => SiloNeurons.Get<IVault>(services, IVault.ForBrain(brainId)).Resolve(secretRef).WaitAsync(ct)).ConfigureAwait(true);
            return !string.IsNullOrWhiteSpace(brainKey) ? brainKey : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogBrainKeyReleaseFailed(_logger, error, integrationId);
            return null;
        }
    }

    private string? TryReleaseDeploymentKey(string integrationId)
        => configuration?.IntegrationValue(integrationId, WebIntegrations.ApiKeyField);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing brain key for web search integration '{IntegrationId}'")]
    private static partial void LogBrainKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: releasing deployment key for web search integration '{IntegrationId}'")]
    private static partial void LogDeploymentKeyReleaseFailed(ILogger logger, Exception error, string integrationId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading user settings variables for web search failed; falling back to module options.")]
    private static partial void WarnSettingsReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Web search provider '{Provider}' failed; trying next fallback.")]
    private static partial void WarnSearchProviderFallback(ILogger logger, Exception exception, SearchProvider provider);
}
