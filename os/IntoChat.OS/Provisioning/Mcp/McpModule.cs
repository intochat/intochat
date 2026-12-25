using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Http;
using IntoChat.Host.Http;
using IntoChat.Provisioning.Mcp;
using IntoChat.Provisioning.Software;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Mcp;

public static class McpHosting
{
    public const string ManifestName = "mcp";

    public static ConnectorDefinition Connector => new(ManifestName, "MCP Servers", ["bearer-token"], [])
    {
        Neurons = [typeof(IMcpToolConnection)],
        IsToolServer = true,
    };

    public static IServiceCollection AddMcpRuntime(this IServiceCollection services, bool allowStdio = true)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddEgressClient(McpClientPool.HttpClientName, allowStdio ? EgressPolicy.LoopbackAllowed : EgressPolicy.Public);
        services.TryAddSingleton(sp => new McpClientPool(
            sp.GetRequiredService<IEgress>(),
            allowStdio,
            sp.GetService<ISoftwareRegistry>(),
            sp.GetServices<SoftwareDescriptor>(),
            sp.GetService<McpVaultSecretResolver>()));
        services.TryAddSingleton<ISoftwareMcpToolProvider>(sp => sp.GetRequiredService<McpClientPool>());
        return services;
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOsEgressHost(configuration);
        services.AddEgressClient(McpClientSession.HttpClientName, McpClientSession.Reach);
        services.AddMcpRuntime(allowStdio: true);
        services.TryAddSingleton<McpClientSession>();
        services.TryAddSingleton<McpServersBootstrap>();
        services.AddHostedService(static sp => sp.GetRequiredService<McpServersBootstrap>());
    }
}
