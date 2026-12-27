using IntoChat.Invocation;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Browser.Contracts;
using System.ComponentModel.DataAnnotations;
using IntoChat.Software.Browser.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Browser;

public sealed class BrowserOptions
{
    [Range(1, 50)]
    public int MaxSearchResults { get; set; } = 10;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(15);
}

internal sealed class BrowserOptionsValidator : IValidateOptions<BrowserOptions>
{
    public ValidateOptionsResult Validate(string? name, BrowserOptions options)
        => options.MaxSearchResults is >= 1 and <= 50 && options.RequestTimeout > TimeSpan.Zero
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("MaxSearchResults must be 1..50 and RequestTimeout must be positive.");
}

[SoftwarePackage("intochat", "browser", "1.0.0")]
public sealed class BrowserSoftware : ISoftware<BrowserOptions, BrowserOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "browser");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(BrowserSoftware),
        NeuronTypes = [typeof(WebSearch), typeof(WebReader), typeof(SkyDiveSession), typeof(BrowserScreen)],
        ContractsAssembly = typeof(ISkyDiveSession).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Browser",
        Description = "Private web search, SSRF-safe Markdown reader, BrowserScreen, and durable Playwright/CDP SkyDive co-browsing.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["browser@1", "skydive@1"],
        Secrets =
        [
            new("provider:brave", "Brave Search API key", Required: false),
            new("provider:tavily", "Tavily Search API key", Required: false),
        ],
        AllowedEgressSniHosts = ["api.search.brave.com", "api.tavily.com"],
    };

    public static void BindOptions(BrowserOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IBrowserAutomationDriver, NoOpBrowserAutomationDriver>();
        services.AddEgressClient("browser.public", EgressPolicy.Public);
        RuntimeProtocol.Register(BrowserScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(BrowserScreen), static () => BrowserScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(BrowserScreen));
        services.AddScreen<BrowserScreen>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, BrowserSettingsContributor>());
    }
}
