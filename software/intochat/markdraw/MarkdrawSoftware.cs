using IntoChat.Software.Markdraw.Contracts;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Markdraw;

public sealed class MarkdrawOptions
{
    [Range(1, 2000)]
    public int MaxNodesPerBoard { get; set; } = 500;
}

[OptionsValidator]
internal sealed partial class MarkdrawOptionsValidator : IValidateOptions<MarkdrawOptions>;

[SoftwarePackage("intochat", "markdraw", "1.0.0")]
public sealed class MarkdrawSoftware : ISoftware<MarkdrawOptions, MarkdrawOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "markdraw");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(MarkdrawSoftware),
        ContractsAssembly = typeof(IMarkdrawCanvas).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Markdraw",
        Description = "Persistent vector diagram canvas with cascading edge cleanup and SVG export to Storage.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["markdraw@1"],
    };

    public static void BindOptions(MarkdrawOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
    }
}
