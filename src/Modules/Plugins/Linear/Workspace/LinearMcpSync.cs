using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

// Binds the brain's Linear remote MCP connection (connection/mcp/linear) to the workspace connection's token, exactly as the
// GitHub connection binds connection/mcp/github: on connect and on every token rotation, and torn down with the last
// connected Linear workspace. Best effort: the workspace connection works without its MCP tools.
internal static class LinearMcpSync
{
    internal const string Title = "Linear MCP";
    internal const string ConnectionKey = "connection/mcp/linear";

    public static async Task SyncAsync(
        BrainId brain,
        string mcpUrl,
        Func<Func<Credential, CancellationToken, Task<bool>>, CancellationToken, Task<bool>> useCredentialAsync,
        Func<NeuronId, IConnection> getConnection,
        ILogger logger)
    {
        try
        {
            await useCredentialAsync(async (credential, _) =>
            {
                var payload = JsonSerializer.Serialize(new LinearMcpConnectPayload(mcpUrl, Title, credential.Value), LinearJson.Default.LinearMcpConnectPayload);
                await getConnection(new NeuronId(brain, "mcp", ConnectionKey)).Connect("bearer-token", payload).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "binding the Linear remote MCP connection");
        }
    }

    public static async Task DisconnectIfLastAsync(
        BrainId brain,
        string connectionId,
        Func<NeuronId, IConnectionCatalog> getCatalog,
        Func<NeuronId, IConnection> getConnection,
        ILogger logger)
    {
        try
        {
            var catalog = await getCatalog(IConnectionCatalog.Id(brain.Value)).Read().ConfigureAwait(true);
            if (catalog.Rows.Any(row => row.ConnectorId == LinearModule.ManifestName && row.ConnectionId != connectionId && row.Status == ConnectionStatus.Connected))
            {
                return;
            }

            await getConnection(new NeuronId(brain, "mcp", ConnectionKey)).Disconnect().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "removing the Linear remote MCP connection");
        }
    }
}
