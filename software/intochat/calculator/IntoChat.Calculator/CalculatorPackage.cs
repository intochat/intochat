using IntoChat.Apps.WorkspaceApps;
using IntoChat.Marketplace.Contracts;
using IntoChat.Software;
using IntoChat.UI.Host.Contracts.WorkspaceApps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Calculator;

[SoftwarePackage("intochat", "calculator", "1.0.0")]
public sealed class CalculatorPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "calculator");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        SoftwareType = typeof(CalculatorPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ICalculatorEngine).Assembly,
        Title = "Calculator",
        Description = "Deterministic scientific calculator with expression history tape.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(CalculatorApp), static () => CalculatorApp.Bundle);
    }
}
