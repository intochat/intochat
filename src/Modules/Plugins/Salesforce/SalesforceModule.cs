using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Salesforce;

public static class SalesforceHosting
{
    public static IReadOnlyList<IntoChat.OS.Limits.ActionDescriptor> Actions { get; } = [new("salesforce.record.write", "write a Salesforce record", null)];

    public static IntegrationSchema Integration { get; } = IntegrationSchema.For("salesforce", "Salesforce")
        .RequiresSecret("ConsumerKey")
        .RequiresSecret("ConsumerSecret");

    public static ConnectorDefinition[] Connectors => [new("salesforce", "Salesforce", ["org-oauth"], ["salesforce"])
    {
        Neurons = [typeof(ISalesforce)],
        Signals = [typeof(Signals.SalesforceWritePrepared), typeof(Signals.SalesforceWriteFailed), typeof(Signals.SalesforceWriteUncertain), typeof(Signals.RecordWritten)],
        OAuthMethods = [new("org-oauth", "https://login.salesforce.com/services/oauth2/authorize", "https://login.salesforce.com/services/oauth2/token",
            ["mcp_api", "refresh_token"], "salesforce", "ConsumerKey", "ConsumerSecret")],
    }];

    public static readonly Uri DefaultMcpEndpoint = new("https://api.salesforce.com/platform/mcp/v1/platform/sobject-all");

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton(TimeProvider.System);
        var options = configuration.GetModuleOptions<SalesforceModuleOptions>("salesforce");
        services.TryAddSingleton(options);
        var endpoint = options.ResolveMcpEndpoint();
        services.TryAddSingleton<ISalesforceProvider>(_ => new SalesforceMcpProvider(endpoint));
    }
}
