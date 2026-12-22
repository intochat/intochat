using System.Reflection;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Http;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Web.Search;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Web;

public static class WebHosting
{
    public const string ManifestName = "webtools";
    internal const string PublicHttpClientName = "IntoChat.Modules.Web.Public";
    internal const string SearchHttpClientName = "IntoChat.Modules.Web.Search";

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
