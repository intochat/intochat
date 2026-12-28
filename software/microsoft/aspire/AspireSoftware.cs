using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Software.Aspire.Contracts;
using Microsoft.Software.Aspire.Internal;

namespace Microsoft.Software.Aspire;

[SoftwarePackage("microsoft", ManifestName, "1.0.0")]
public sealed class AspireSoftware : ISoftware<AspireOptions, AspireOptionsValidator>
{
    public const string ManifestName = "aspire";
    public const string AppHostDirectoryConfigKey = "IntoChatOS:AppHostDirectory";

    public static readonly SoftwareId PackageId = new("microsoft", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Microsoft .NET Aspire",
        Description = ".NET Aspire official MCP provider and reactive IAspireMonitor grain emitting AspireExceptionDetected and AspireResourceUnhealthy signals.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(AspireSoftware),
        NeuronTypes = [typeof(AspireMonitor)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAspireMonitor).Assembly,
        Mcp = SoftwareMcp.Stdio(
            command: "aspire",
            arguments: ["mcp", "start", "--non-interactive"],
            workingDirectoryConfigurationKey: AppHostDirectoryConfigKey),
        AllowedEgressSniHosts = ["localhost", "127.0.0.1"],
    };

    public static void BindOptions(AspireOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton(Descriptor);
        var section = configuration.GetSection(SoftwareConfiguration.Section(PackageId));
        services.AddOptions<AspireOptions>().Configure(opts => BindOptions(opts, section));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AspireOptions>, AspireOptionsValidator>());
    }
}
