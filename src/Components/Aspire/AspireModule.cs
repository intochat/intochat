using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Host.Execution;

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

    public static System.Reflection.Assembly? Contracts => typeof(IDeployment).Assembly;

    // Candidate builds receive model credentials and their own fresh stores.
    public const string WorkdirField = "Workdir";
    public const string CandidateModelField = "CandidateModel";
    // Each role's front (its fixed port) as JSON, {role: url}: a roll reaches an instance the way the front does.
    public const string FrontsField = "Fronts";

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("aspire", "Aspire")
        .RequiresSetting(WorkdirField)
        .OffersSetting(FrontsField)
        .OffersSecret(CandidateModelField);

    // Discovery refuses a connector without an authentication method; the deployment's Workdir is its only credential.
    public static ConnectorDefinition Connector => new("aspire", "Aspire", ["deployment"], ["aspire"])
    {
        Neurons = [typeof(IAspire), typeof(ICandidate), typeof(IDeployment)],
        Signals = [typeof(AspireTelemetryChanged), typeof(AspireResourceChanged), typeof(AspireCommandRequested), typeof(AspireCommandExecuted), typeof(AspireCommandRefused), typeof(CandidatePromoted), typeof(CandidateFailed), typeof(DeploymentChanged)],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IProcessRunner, SystemProcessRunner>();
        services.TryAddSingleton<Bridge.AspireHostStore>();
        services.TryAddSingleton<Bridge.AspireBridgeClient>();
        services.TryAddSingleton<Bridge.IAspireRuntimeBridge>(provider => provider.GetRequiredService<Bridge.AspireBridgeClient>());
        services.AddHostedService(provider => provider.GetRequiredService<Bridge.AspireBridgeClient>());
        services.TryAddSingleton(AspireInstance.FromEnvironment());
        services.TryAddSingleton<Candidates.ICandidateSlotPool>(provider =>
        {
            var options = provider.GetService<IOptions<AspireOptions>>()?.Value ?? new AspireOptions();
            return new Candidates.CandidateSlotLeasePool(options.ToSlotPoolOptions());
        });

        services.TryAddSingleton<Candidates.ProcessCandidateHost>();
        services.TryAddSingleton<Candidates.IAcaJobTokenProvider, Candidates.DefaultAzureAcaJobTokenProvider>();

        var modeValue = configuration.GetSection(ModuleConfiguration.ModuleOptionsSection(ManifestName))[nameof(AspireOptions.CandidateHostMode)];
        var parsedMode = Enum.TryParse<CandidateHostMode>(modeValue, ignoreCase: true, out var hostMode)
            ? hostMode
            : CandidateHostMode.AgentDevSlots;
        switch (parsedMode)
        {
            case CandidateHostMode.Process:
                services.TryAddSingleton<Candidates.ICandidateHost>(static sp => sp.GetRequiredService<Candidates.ProcessCandidateHost>());
                break;
            case CandidateHostMode.AcaJob:
                services.TryAddSingleton<Candidates.ICandidateHost, Candidates.AcaJobCandidateHost>();
                break;
            case CandidateHostMode.ConnectedDevice:
                services.TryAddSingleton<Candidates.AgentDevSlotsCandidateHost>();
                services.TryAddSingleton<Candidates.ConnectedDeviceCandidateHost>();
                services.TryAddSingleton<Candidates.ICandidateHost>(static sp => sp.GetRequiredService<Candidates.ConnectedDeviceCandidateHost>());
                break;
            default:
                services.TryAddSingleton<Candidates.ICandidateHost, Candidates.AgentDevSlotsCandidateHost>();
                break;
        }

        services.TryAddSingleton<Deployment.IClusterHost, Deployment.AspireCliClusterHost>();
        services.TryAddSingleton<Verification.CandidateLiveVerifier>();
        services.TryAddSingleton<Verification.ICandidateVerifier>(sp => sp.GetRequiredService<Verification.CandidateLiveVerifier>());
        services.TryAddSingleton<IntoChat.OS.Modules.Apps.Flows.IEngineerCandidateHostVerifier>(sp => sp.GetRequiredService<Verification.CandidateLiveVerifier>());
        // The Aspire app (Screens/AspireApp) ships with this component.
        services.AddSingleton(new CompiledAppsRegistration(typeof(AspireModule).Assembly));
    }
}
