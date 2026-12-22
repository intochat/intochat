using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Passenger;

[Module(ManifestName)]
public sealed class PassengerModule : Module
{
    internal const string ManifestName = "passenger";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [Need.HttpClient(PassengerBinary.HttpClientName, requestsPerMinute: 10)],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IPassengerIde).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(PluginsWebJsonContext.Default);
        services.AddEgressClient(PassengerBinary.HttpClientName, EgressPolicy.Public);
        services.TryAddSingleton<PassengerBinary>();
    }
}
