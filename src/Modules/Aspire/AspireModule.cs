using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Aspire;

[IntoChat.OS.Modules.Module(ManifestName)]
public sealed partial class AspireModule : IntoChat.OS.Modules.IModule
{
    public const string ManifestName = "aspire";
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

    private static IntoChat.OS.Modules.ModuleDescriptor ConfigureDescriptor(IntoChat.OS.Modules.ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = typeof(IAspire).Assembly,
            Settings = [IntoChat.OS.Modules.Setting.Of<AspireOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
            Integrations = [Integration],
            Connectors = [Connector],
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
    }
}
