using IntoChat.Software.Spaces.Contracts;
using System.ComponentModel.DataAnnotations;
using IntoChat.Software.Spaces.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Spaces;

public sealed class SpacesOptions
{
    [Range(1, 500)]
    public int MaxChannelsPerSpace { get; set; } = 100;

    [Range(1, 10000)]
    public int MaxMembersPerSpace { get; set; } = 500;
}

[OptionsValidator]
internal sealed partial class SpacesOptionsValidator : IValidateOptions<SpacesOptions>;

[SoftwarePackage("intochat", "spaces", "1.0.0")]
public sealed class SpacesSoftware : ISoftware<SpacesOptions, SpacesOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "spaces");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(SpacesSoftware),
        ContractsAssembly = typeof(ISpace).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Spaces",
        Description = "Encrypted community and team Spaces with signed invites and CAS-grounded skill crystallization.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["spaces@1"],
    };

    public static void BindOptions(SpacesOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<SpaceInviteSigner>();
    }
}
