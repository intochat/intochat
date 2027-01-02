using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using Zaneris.Software.Passenger.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Zaneris.Software.Passenger.Internal;

namespace Zaneris.Software.Passenger;

[SoftwarePackage("zaneris", "passenger", "1.0.0")]
public sealed class PassengerSoftware : ISoftware<PassengerOptions, PassengerOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("zaneris", "passenger");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Zaneris Passenger",
        Description = "Passenger IDE for agents: symbol search, usages, diagnostics, refactoring, builds and tests over MCP.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(PassengerSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(PassengerOptions).Assembly,
        ProvidedCapabilities = ["ide.passenger@1"],
    };

    public static void BindOptions(PassengerOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddOptions<PassengerOptions>().Bind(configuration.GetSection("IntoChatOS:Software:zaneris:passenger"));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<PassengerOptions>, PassengerOptionsValidator>());
        services.AddEgressClient(PassengerBinary.HttpClientName, EgressPolicy.Public);
        services.TryAddSingleton(static sp => new PassengerBinary(
            sp.GetRequiredService<IEgress>(),
            Path.Combine(HomeOf(sp.GetRequiredService<IConfiguration>()), "tools", "passenger"),
            PassengerRelease.ForThisComputer()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISoftwareMcpServer, PassengerMcpServer>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IDevStackServiceContributor, PassengerDevStackContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, PassengerSettingsContributor>());
    }

    private static string HomeOf(IConfiguration configuration)
        => configuration["IntoChatOS:Home"] is { Length: > 0 } home
            ? Path.GetFullPath(home)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
}
