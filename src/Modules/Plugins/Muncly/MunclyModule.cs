using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Muncly;

public static class MunclyHosting
{
    public const string ManifestName = "muncly";
    public const string BaseUrlField = "BaseUrl";
    public const string ToolSetsField = "ToolSets";

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For(ManifestName, "Muncly CRM")
        .OffersSetting(BaseUrlField)
        .OffersSetting(ToolSetsField);

    public static ConnectorDefinition Connector => new(ManifestName, "Muncly CRM", ["bearer-token"], [])
    {
        Neurons = [],
        Signals = [typeof(MunclyOpen), typeof(MunclyConnect), typeof(MunclyReload)],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(MunclyOptions.EmbedHttpClientName, EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(static client => client.Timeout = MunclyOptions.EmbedCheckBudget);
    }
}
