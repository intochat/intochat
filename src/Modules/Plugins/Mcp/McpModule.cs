using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Host.ServiceDefaults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Mcp;

[Module(ManifestName)]
public sealed class McpModule : Module
{
    internal const string ManifestName = "mcp";

    public static ConnectorDefinition Connector => new(ManifestName, "MCP Servers", ["bearer-token"], [])
    {
        Neurons = [typeof(IMcpToolConnection)],
        IsToolServer = true,
    };

    public static ModuleManifest Manifest { get; } = new(
        Provides: [Capability.Tools.V1],
        Requires: [],
        Needs: [Need.HttpClient("mcp", requestsPerMinute: 120)],
        Settings: [Setting.Of<McpModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: [])
    {
        Actions = [new("mcp.tool.run", "run an MCP tool", null)],
    };

    public static System.Reflection.Assembly? Contracts { get; } = typeof(IMcpToolConnection).Assembly;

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
