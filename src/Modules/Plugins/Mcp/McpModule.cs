using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Mcp;

public static class McpHosting
{
    public const string ManifestName = "mcp";

    public static IReadOnlyList<IntoChat.OS.Limits.ActionDescriptor> Actions { get; } = [new("mcp.tool.run", "run an MCP tool", null)];

    public static ConnectorDefinition Connector => new(ManifestName, "MCP Servers", ["bearer-token"], [])
    {
        Neurons = [typeof(IMcpToolConnection)],
        IsToolServer = true,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(McpClientSession.HttpClientName, McpClientSession.Reach);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMcpConnectionSeedProvider, MicrosoftLearnMcpSeedProvider>());
        services.TryAddSingleton<McpServersBootstrap>();
        services.AddHostedService(static sp => sp.GetRequiredService<McpServersBootstrap>());
    }
}
