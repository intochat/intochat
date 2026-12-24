using IntoChat.Capabilities.Http;
using IntoChat.Modules.Web;
using IntoChat.Modules.Web.Search;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Browser;

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserPackage : ISoftware
{
    public const string ManifestName = "browser";
    internal const string PublicHttpClientName = "IntoChat.Modules.Web.Public";
    internal const string SearchHttpClientName = "IntoChat.Modules.Web.Search";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(BrowserPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IWebSearch).Assembly,
        Title = "IntoChat Browser",
        Description = "Web reading, search, and isolated browser sessions (local or IntoChat Cloud).",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Integrations = WebIntegrations.All,
        Connectors = WebIntegrations.Connectors,
    };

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
