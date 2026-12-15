using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Mcp;

// A connector's remote MCP connection ({brain}/connection/mcp/{name}), bound to one of the brain's connections of that connector:
// to its token on connect and on every rotation, when the token is one the MCP server takes. A connection that leaves unbinds it
// whatever token it holds, then hands it to another connection still connected, which binds it to its own token; so it never keeps
// a removed connection's token. Best effort: a connection works without its MCP tools.
internal sealed partial record RemoteMcpBinding(string ConnectorId, string McpKey, string Url, string Title, Func<string, bool> Accepts)
{
    public static bool AnyToken(string token) => !string.IsNullOrWhiteSpace(token);

    private NeuronId McpOf(BrainId brain) => new(brain, "mcp", McpKey);

    // Binds the MCP connection to this connection's token, when the MCP server takes it; true when it was bound.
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
                var payload = JsonSerializer.Serialize(new RemoteMcpPayload(Url, Title, credential.Value), RemoteMcpJson.Default.RemoteMcpPayload);
                await getConnection(McpOf(brain)).Connect("bearer-token", payload).ConfigureAwait(true);
                return true;
            }, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Warn_binding(logger, error, McpKey);
            return false;
        }
    }

    // A connection leaves: the MCP connection is unbound, then offered to each other connection of the connector still connected
    // until one binds it (handOver names it by connection id and answers whether it bound).
    public async Task ReleaseAsync(
        BrainId brain,
        string connectionId,
        Func<NeuronId, IConnectionCatalog> getCatalog,
        Func<NeuronId, IConnection> getConnection,
        Func<string, Task<bool>> handOver,
        ILogger logger)
    {
        try { await getConnection(McpOf(brain)).Disconnect().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { Log.Warn_unbinding(logger, error, McpKey); }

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
            Log.Warn_handing_to_another_connection(logger, error, McpKey, ConnectorId);
        }
    }

    // LoggerMessage partials live in a class below the enclosing record: the framework's LoggerMessage generator only
    // handles methods whose parent is a class declaration, and RemoteMcpBinding is a record.
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "binding {McpKey}")]
        internal static partial void Warn_binding(ILogger logger, Exception exception, string McpKey);
        [LoggerMessage(Level = LogLevel.Warning, Message = "unbinding {McpKey}")]
        internal static partial void Warn_unbinding(ILogger logger, Exception exception, string McpKey);
        [LoggerMessage(Level = LogLevel.Warning, Message = "handing {McpKey} to another {ConnectorId} connection")]
        internal static partial void Warn_handing_to_another_connection(ILogger logger, Exception exception, string McpKey, string ConnectorId);
    }
}

internal sealed record RemoteMcpPayload(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("token")] string Token);

[JsonSerializable(typeof(RemoteMcpPayload))]
internal sealed partial class RemoteMcpJson : JsonSerializerContext;
