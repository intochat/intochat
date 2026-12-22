using System.Reflection;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Web.Search;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Web;

[Module(ManifestName)]
public sealed class WebModule : IntoChat.OS.Modules.Module
{
    internal const string ManifestName = "webtools";
    internal const string PublicHttpClientName = "IntoChat.OS.Modules.Web.Public";
    internal const string SearchHttpClientName = "IntoChat.OS.Modules.Web.Search";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.HttpClient(ManifestName, requestsPerMinute: 60)],
        Settings: [Setting.Of<WebModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static IntegrationSchema[] Integrations => WebIntegrations.All;

    public static ConnectorDefinition[] Connectors => WebIntegrations.Connectors;

    public static Assembly? Contracts => typeof(IWebSearch).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEgressClient(PublicHttpClientName, EgressPolicy.Public).ConfigureHttpClient(static client =>
        {
            client.Timeout = HostBoundHttp.Timeout;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebRead/1.0");
        });
        services.AddEgressClient(SearchHttpClientName, EgressPolicy.LoopbackAllowed).ConfigureHttpClient(static client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebSearch/1.0");
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<SearchAdapterRegistration, FreeWebSearchRegistration>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<SearchAdapterRegistration, SearxngSearchRegistration>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<SearchAdapterRegistration, BraveSearchRegistration>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<SearchAdapterRegistration, TavilySearchRegistration>());
    }
}
