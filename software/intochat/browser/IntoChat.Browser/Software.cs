using IntoChat.Capabilities.Http;
using IntoChat.Modules.Web;
using IntoChat.Modules.Web.Search;
using IntoChat.Secrets;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Browser;

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserPackage : ISoftware
{
    public const string ManifestName = "browser";
    public static readonly SoftwareId PackageId = new("intochat", ManifestName);
    internal const string PublicHttpClientName = "IntoChat.Modules.Web.Public";
    internal const string SearchHttpClientName = "IntoChat.Modules.Web.Search";

    public static SoftwareDescriptor Descriptor { get; } = new SoftwareDescriptor(PackageId, "1.0.0")
    {
        SoftwareType = typeof(BrowserPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IWebSearch).Assembly,
        Title = "IntoChat Browser",
        Description = "Web reading, search, and isolated browser sessions (local or IntoChat Cloud).",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Secrets =
        [
            new SecretDeclaration("provider:brave", "Brave Search API Key", AllowedSniHosts: ["api.search.brave.com"]),
            new SecretDeclaration("provider:tavily", "Tavily API Key", AllowedSniHosts: ["api.tavily.com"]),
        ],
        AllowedEgressSniHosts = ["api.search.brave.com", "api.tavily.com", "html.duckduckgo.com", "en.wikipedia.org"],
    }.WithConnectors(WebIntegrations.Connectors);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSoftwareHttpClient(PublicHttpClientName, EgressPolicy.Public, configure: static client =>
        {
            client.Timeout = HostBoundHttp.Timeout;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebRead/1.0");
        });

        services.AddSoftwareHttpClient(SearchHttpClientName, EgressPolicy.LoopbackAllowed, configure: static client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebSearch/1.0");
        });

        services.AddSoftwareHttpClient<BraveSearch>(
            PackageId,
            EgressPolicy.Public,
            SecretHeaderBinding.Header("X-Subscription-Token", "provider:brave"),
            configure: static client =>
            {
                client.BaseAddress = new Uri("https://api.search.brave.com/res/v1/");
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebSearch/1.0");
            });

        services.AddSoftwareHttpClient<TavilySearch>(
            PackageId,
            EgressPolicy.Public,
            SecretHeaderBinding.Bearer("provider:tavily"),
            configure: static client =>
            {
                client.BaseAddress = new Uri("https://api.tavily.com/");
                client.Timeout = TimeSpan.FromSeconds(15);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChatOS-WebSearch/1.0");
            });

        services.AddTransient<ISearchAdapter>(static sp => sp.GetRequiredService<BraveSearch>());
        services.AddTransient<ISearchAdapter>(static sp => sp.GetRequiredService<TavilySearch>());
    }
}
