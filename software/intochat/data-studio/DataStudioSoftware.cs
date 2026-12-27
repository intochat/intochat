using IntoChat.Invocation;
using IntoChat.Sdk.Data;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.DataStudio.Contracts;
using IntoChat.Software.DataStudio.Internal;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.DataStudio;

public sealed class DataStudioOptions
{
    [Range(1, 10000)]
    public int DefaultMaxRows { get; set; } = 200;
}

[OptionsValidator]
internal sealed partial class DataStudioOptionsValidator : IValidateOptions<DataStudioOptions>;

[SoftwarePackage("intochat", "data-studio", "1.0.0")]
public sealed class DataStudioSoftware : ISoftware<DataStudioOptions, DataStudioOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("intochat", "data-studio");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(DataStudioSoftware),
        NeuronTypes = [typeof(Internal.DataStudio), typeof(DataStudioScreen)],
        ContractsAssembly = typeof(IDataStudio).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Data Studio",
        Description = "Polyglot SQL, SQLite StorageRef, CSV, and Cypher 25 workbench powered by IntoChat.Sdk.Data and IntoChat.Sdk.Storage.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        ProvidedCapabilities = ["data-studio@1"],
    };

    public static void BindOptions(DataStudioOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IDataSourceRegistry, DataSourceRegistry>();
        RuntimeProtocol.Register(DataStudioScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(DataStudioScreen), static () => DataStudioScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(DataStudioScreen));
        services.AddScreen<DataStudioScreen>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, DataStudioSettingsContributor>());
    }
}
