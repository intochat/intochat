using System.Runtime.CompilerServices;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Mcp;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Aspire;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class AspireModule : ISoftware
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

    public static SoftwareDescriptor Descriptor { get; } = new SoftwareDescriptor(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(AspireModule),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAspire).Assembly,
    }.WithConnectors(Connector);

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
