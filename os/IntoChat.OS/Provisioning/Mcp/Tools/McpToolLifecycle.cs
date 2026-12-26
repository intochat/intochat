using IntoChat.Sdk.Tools;
using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace IntoChat.Mcp;

internal static partial class McpToolLifecycle
{
    public static bool TryPrepareEndpoint(McpConnectionConfig config, out Uri endpoint)
    {
        try { endpoint = McpClientSession.ValidateEndpoint(config.Url, config.Command); McpToolStateMapper.ValidateHeaderName(config.HeaderName); return true; }
        catch (ArgumentException) { endpoint = null!; return false; }
    }

    public static async Task FailValidationAsync(McpToolConnection neuron, McpConnectionConfig config)
    {
        const string msg = "An MCP server URL is an absolute http(s) URL without credentials.";
        var failed = McpToolStateMapper.BuildValidationFailedState(neuron.CurrentSnapshot, config, msg, neuron.NowUtc());
        await neuron.CommitStateAsync(failed, new McpServerChanged(McpToolStateMapper.ToServerState(failed))).ConfigureAwait(true);
        await neuron.MarkFailingAsync(msg).ConfigureAwait(true);
    }

    public static async Task CompleteConnectProbeAsync(McpToolConnection neuron, Uri endpoint, McpNormalizedConfig normalized, McpConnectionConfig config)
    {
        try
        {
            Func<Uri, CancellationToken, Task<McpClient>> connect = !string.IsNullOrWhiteSpace(config.Command)
                ? (_, token) => neuron.Session.CreateStdioClientAsync(normalized.Title, config.Command, config.Arguments, config.WorkingDirectory, token)
                : neuron.CreateClientAsync;
            var tools = await neuron.Session.ListToolsAsync(endpoint, connect, CancellationToken.None).ConfigureAwait(true);
            var connected = McpToolStateMapper.BuildConnectedState(neuron.CurrentSnapshot, normalized, config, tools, neuron.NowUtc(), fromNeuronConnect: true);
            await neuron.CommitStateAsync(connected, new ConnectionUpdated(neuron.KeyRef.Connector, neuron.KeyRef.Connection), new McpServerChanged(McpToolStateMapper.ToServerState(connected))).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnConnectFailed(neuron.LogRef, ex, normalized.Url);
            var failed = McpToolStateMapper.BuildFailedState(neuron.CurrentSnapshot, normalized, null, ex.Message, neuron.NowUtc());
            await neuron.CommitStateAsync(failed, new McpServerChanged(McpToolStateMapper.ToServerState(failed))).ConfigureAwait(true);
            await neuron.MarkFailingAsync(ex.Message).ConfigureAwait(true);
        }
    }

    public static async Task SaveServerStateAsync(McpToolConnection neuron, McpToolConnectionState next, bool publishConnectionEvent)
    {
        var serverChanged = new McpServerChanged(McpToolStateMapper.ToServerState(next));
        if (publishConnectionEvent && McpToolStateMapper.TryParseAddress(neuron.NeuronId, out var connectorId, out var connectionId))
        {
            try
            {
                await neuron.RecordStateAsync(next, new ConnectionConnected(connectorId, connectionId, next.AuthMethodId, next.Account, next.ProbedAt)).ConfigureAwait(true);
                await neuron.PublishEventAsync(new ConnectionDescribed(connectorId, connectionId, next.Title, next.Url, next.Tools.Length)).ConfigureAwait(true);
                await neuron.PublishEventAsync(serverChanged).ConfigureAwait(true);
                return;
            }
            catch (Exception error) when (error is not OperationCanceledException) { WarnSaveState(neuron.LogRef, error); }
        }
        await neuron.CommitStateAsync(next, serverChanged).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed connecting MCP server '{Url}'.")]
    private static partial void WarnConnectFailed(ILogger logger, Exception exception, string url);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Saving MCP server state without connection catalog registration.")]
    private static partial void WarnSaveState(ILogger logger, Exception exception);
}
