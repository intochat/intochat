using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Log;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

// Binds the brain's Linear remote MCP connection (connection/mcp/linear) to the workspace connection's token, exactly as the
// GitHub connection binds connection/mcp/github: on connect and on every token rotation. A workspace that leaves unbinds it and
// hands it to a workspace still connected (ReleaseAsync). Best effort: the workspace connection works without its MCP tools.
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

    // A workspace leaves: the MCP connection is unbound whatever token it holds (the leaving workspace's, maybe), then handed to a
    // workspace still connected, if any, which binds it to its own token. It never keeps a removed workspace's token.
    public static async Task ReleaseAsync(
        BrainId brain,
        string connectionId,
        Func<NeuronId, IConnectionCatalog> getCatalog,
        Func<NeuronId, IConnection> getConnection,
        Func<string, Task> rebind,
        ILogger logger)
    {
        try
        {
            await getConnection(new NeuronId(brain, "mcp", ConnectionKey)).Disconnect().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "removing the Linear remote MCP connection");
        }

        try
        {
            var catalog = await getCatalog(IConnectionCatalog.Id(brain.Value)).Read().ConfigureAwait(true);
            if (catalog.Rows.FirstOrDefault(row => row.ConnectorId == LinearModule.ManifestName && row.ConnectionId != connectionId
                && row.Status == ConnectionStatus.Connected) is { } other)
            {
                await rebind(other.ConnectionId).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogSwallowed(error, "handing the Linear remote MCP connection to another workspace");
        }
    }
}
