using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Options;
using IntoChat.Modules.Web;

namespace IntoChat.Software.IntoChat.Browser;

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", "browser"), "1.0.0")
    {
        SoftwareType = typeof(BrowserPackage),
        ConfigureServicesAction = WebHosting.ConfigureServices,
        ContractsAssembly = typeof(IWebSearch).Assembly,
        Title = "IntoChat Browser",
        Description = "Web reading, search, and isolated browser sessions (local or IntoChat Cloud).",
        Isolation = SoftwareIsolation.OsNativeSandbox,
        AllowOsNativeFallback = true,
        Needs = [Need.HttpClient(WebHosting.ManifestName, requestsPerMinute: 60)],
        Integrations = WebHosting.Integrations,
        Connectors = WebHosting.Connectors,
        Settings = [Setting.Of<WebModuleOptions>(ModuleConfiguration.ModuleOptionsSection(WebHosting.ManifestName))],
    };
}
