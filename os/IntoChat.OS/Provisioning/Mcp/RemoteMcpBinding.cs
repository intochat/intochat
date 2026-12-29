using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Plugins;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Logging;

namespace IntoChat.Mcp;

internal sealed partial record RemoteMcpBinding(string ConnectorId, string McpKey, string Url, string Title, Func<string, bool> Accepts)
{
    public static bool AnyToken(string token) => !string.IsNullOrWhiteSpace(token);

    private NeuronId McpOf(BrainId brain) => new(brain, "mcp", McpKey);

    public async Task<bool> BindAsync(
        BrainId brain,
        Func<Func<Credential, CancellationToken, Task<bool>>, CancellationToken, Task<bool>> useCredentialAsync,
        Func<NeuronId, IConnection> getConnection,
        ILogger logger)
    {
        try
        {
            return await useCredentialAsync(async (credential, _) =>
            {
                if (!Accepts(credential.Value)) { return false; }
                var payload = JsonSerializer.Serialize(new RemoteMcpPayload(Url, Title, credential.Value), PluginsPascalJsonContext.Default.RemoteMcpPayload);
                await getConnection(McpOf(brain)).Connect("bearer-token", payload).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.WarnBinding(logger, error, McpKey);
            return false;
        }
    }

    public async Task ReleaseAsync(
        BrainId brain,
        string connectionId,
        Func<NeuronId, IConnectionCatalog> getCatalog,
        Func<NeuronId, IConnection> getConnection,
        Func<string, Task<bool>> handOver,
        ILogger logger)
    {
        try { await getConnection(McpOf(brain)).Disconnect().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { Log.WarnUnbinding(logger, error, McpKey); }
        try
        {
            var catalog = await getCatalog(IConnectionCatalog.Id(brain.Value)).Read().ConfigureAwait(true);
            foreach (var row in catalog.Rows)
            {
                if (row.ConnectorId == ConnectorId && row.ConnectionId != connectionId && row.Status == ConnectionStatus.Connected
                    && await handOver(row.ConnectionId).ConfigureAwait(true))
                {
                    return;
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.WarnHandover(logger, error, McpKey, ConnectorId);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Binding remote MCP '{McpKey}' failed.")]
        internal static partial void WarnBinding(ILogger logger, Exception exception, string mcpKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Unbinding remote MCP '{McpKey}' failed.")]
        internal static partial void WarnUnbinding(ILogger logger, Exception exception, string mcpKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Handing over remote MCP '{McpKey}' to another '{ConnectorId}' connection failed.")]
        internal static partial void WarnHandover(ILogger logger, Exception exception, string mcpKey, string connectorId);
    }
}

internal sealed record RemoteMcpPayload(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("token")] string Token);
