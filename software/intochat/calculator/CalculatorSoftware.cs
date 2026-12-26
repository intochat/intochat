using IntoChat.Software.Calculator.Contracts;
using IntoChat.Sdk.Settings;
using System.ComponentModel.DataAnnotations;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.Settings.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Calculator;

public sealed class CalculatorOptions
{
    [Range(1, 500)]
    public int MaxTapeEntries { get; set; } = 50;

    [Range(1, 15)]
    public int SignificantDigits { get; set; } = 12;
}

[OptionsValidator]
internal sealed partial class CalculatorOptionsValidator : IValidateOptions<CalculatorOptions>;

[SoftwarePackage("intochat", "calculator", "1.0.0")]
public sealed class CalculatorSoftware : ISoftware<CalculatorOptions, CalculatorOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "calculator");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(CalculatorSoftware),
        ContractsAssembly = typeof(ICalculator).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Calculator",
        Description = "Deterministic scientific calculator with persistent expression tape.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["calculator@1"],
    };

    public static void BindOptions(CalculatorOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScreen<Internal.CalculatorScreen>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, Internal.CalculatorSettingsContributor>());
    }
}
