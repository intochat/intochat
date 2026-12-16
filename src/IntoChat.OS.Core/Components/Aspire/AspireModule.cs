using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Aspire;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class AspireModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "aspire";

    public static DigitalBrain.Modules.ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [DigitalBrain.Modules.Setting.Of<AspireOptions>(DigitalBrain.Modules.Configuration.ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IAspire).Assembly;

    // AppHost hosting projections supply workdir, fronts, and model credentials.
    public const string WorkdirField = "Workdir";
    public const string CandidateModelField = "CandidateModel";
    // Each role's front (its fixed port) as JSON, {role: url}.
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
        services.AddHostedService(provider => provider.GetRequiredService<Bridge.AspireBridgeClient>());
        services.TryAddSingleton(AspireInstance.FromEnvironment());
        services.TryAddSingleton<Domain.ISelfUpgradeLeaseVerifier>(sp =>
            new Domain.CandidateReportSelfUpgradeLeaseVerifier(configuration, sp.GetService<TimeProvider>()));
        services.AddSingleton<IMcpConnectionSeedProvider, Bridge.AspireMcpSeedProvider>();
        // The Aspire app (Screens/AspireApp) ships with this component.
        services.AddSingleton(new CompiledAppsRegistration(typeof(AspireModule).Assembly));
    }
}
