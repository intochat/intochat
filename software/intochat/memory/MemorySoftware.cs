using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Memory.Contracts;
using IntoChat.Capabilities;
using IntoChat.Software.Memory.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Memory;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class MemorySoftware : ISoftware<MemoryOptions, MemoryOptionsValidator>
{
    public const string ManifestName = "memory";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Memory",
        Description = "Scoped AI cognitive memory referencing IntoChat.Sdk.Storage via StorageRef, IMemoryGraph, and IVectorIndex.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MemorySoftware),
        NeuronTypes = [typeof(BrainMemory), typeof(BrainMemoryCompatibility), typeof(BrainMemoryScreen)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMemory).Assembly,
        Provides = [new CapabilityId("memory", 1)],
        ProvidedCapabilities = ["memory.store", "memory.search"],
    };

    public static void BindOptions(MemoryOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IMemoryScopeAuthorizer, LatticeMemoryScopeAuthorizer>();
        services.TryAddSingleton<IVectorIndex>(sp =>
            new PgVectorHybridStore(
                sp.GetService<Npgsql.NpgsqlDataSource>(),
                sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton<IMemoryGraph, InMemoryZettelGraph>();
        RuntimeProtocol.Register(BrainMemoryScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(BrainMemoryScreen), static () => BrainMemoryScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(BrainMemoryScreen));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, MemorySettingsContributor>());
    }
}
