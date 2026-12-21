using System.Runtime.CompilerServices;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules.Configuration;
using IntoChat.Aspire.Screens;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Aspire;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class AspireModule : DigitalBrain.Modules.Module
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void RegisterBundles() => CompiledAppBundles.Register(typeof(AspireApp), static () => AspireApp.Bundle);
#pragma warning restore CA2255
    internal const string ManifestName = "aspire";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<AspireOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IAspire).Assembly;

    public const string WorkdirField = "Workdir";
    public const string CandidateModelField = "CandidateModel";
    public const string FrontsField = "Fronts";

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("aspire", "Aspire")
        .RequiresSetting(WorkdirField)
        .OffersSetting(FrontsField)
        .OffersSecret(CandidateModelField);

    public static ConnectorDefinition Connector => new("aspire", "Aspire", ["deployment"], ["aspire"])
    {
        Neurons = [typeof(IAspire)],
        Signals = [typeof(AspireTelemetryChanged), typeof(AspireResourceChanged), typeof(AspireCommandRequested), typeof(AspireCommandExecuted), typeof(AspireCommandRefused)],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<Bridge.AspireHostStore>();
        services.TryAddSingleton<Bridge.AspireBridgeClient>();
        services.TryAddSingleton<Bridge.IAspireRuntimeBridge>(provider => provider.GetRequiredService<Bridge.AspireBridgeClient>());
        _ = services.AddHostedService(provider => provider.GetRequiredService<Bridge.AspireBridgeClient>());
        services.TryAddSingleton(AspireInstance.FromEnvironment());
        services.TryAddSingleton(sp => new Domain.CandidateReportSelfUpgradeLeaseVerifier(configuration, sp.GetService<TimeProvider>()));
        _ = services.AddSingleton<IMcpConnectionSeedProvider, Bridge.AspireMcpSeedProvider>();
        if (!services.Any(static d => d.ServiceType == typeof(CompiledAppsRegistration)
            && d.ImplementationInstance is CompiledAppsRegistration reg && reg.Assembly == typeof(AspireModule).Assembly))
        {
            _ = services.AddSingleton(new CompiledAppsRegistration(typeof(AspireModule).Assembly));
        }
    }
}
