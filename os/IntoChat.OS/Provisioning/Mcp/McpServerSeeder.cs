using System.Text.Json;
using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Host.Configuration;
using IntoChat.Plugins;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Mcp;

internal static partial class McpServerSeeder
{
    public static async Task<bool> ApplyOwnerSeedsAsync(
        IServiceProvider services,
        IReadOnlyList<IMcpConnectionSeedProvider> seedProviders,
        Func<NeuronId, IMcpToolConnection> resolveToolConnection,
        Func<NeuronId, IConnection> resolveConnection,
        BrainId ownerBrain,
        HashSet<string> seeded,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var anyPending = false;
        foreach (var provider in seedProviders)
        {
            var seed = await TryResolveSeedAsync(provider, logger, cancellationToken).ConfigureAwait(false);
            if (seed is null || string.IsNullOrWhiteSpace(seed.Name) || seeded.Contains(seed.Name)) { continue; }
            try { await ApplySeedAsync(services, resolveToolConnection, resolveConnection, ownerBrain, seed, cancellationToken).ConfigureAwait(false); seeded.Add(seed.Name); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                anyPending = true;
                DebugSeedDeferred(logger, error, seed.Name);
            }
        }
        return anyPending;
    }

    private static async Task<McpConnectionSeed?> TryResolveSeedAsync(IMcpConnectionSeedProvider provider, ILogger logger, CancellationToken cancellationToken)
    {
        try { return await provider.ResolveAsync(IntoChatOSNames.DefaultOwnerBrainId, cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            DebugSeedProviderFailed(logger, error, provider.GetType().Name);
            return null;
        }
    }

    private static async Task ApplySeedAsync(
        IServiceProvider services,
        Func<NeuronId, IMcpToolConnection> resolveToolConnection,
        Func<NeuronId, IConnection> resolveConnection,
        BrainId ownerBrain,
        McpConnectionSeed seed,
        CancellationToken cancellationToken)
    {
        var edge = services.GetService<CallerAuthority>();
        using var edgeScope = edge?.Enter(edge.RelayedPerson(ownerBrain.Value, ownerBrain.Value, ownerBrain));
        var id = IMcpToolConnection.NeuronIdOf(ownerBrain, seed.Name);
        var toolConnection = resolveToolConnection(id);
        var state = await toolConnection.ReadState(cancellationToken).ConfigureAwait(false);
        if (state.Connected || !string.IsNullOrWhiteSpace(state.Url)) { return; }
        if (string.IsNullOrWhiteSpace(seed.Token)) { await toolConnection.ConnectServer(seed.Config, cancellationToken).ConfigureAwait(false); return; }
        await resolveConnection(id).Connect("bearer-token", SerializeSeedPayload(seed.Config, seed.Token)).ConfigureAwait(false);
    }

    public static string SerializeSeedPayload(McpConnectionConfig config, string token) => JsonSerializer.Serialize(
        new McpSeedPayloadWire(config.Url, config.Title, config.HeaderName, config.HeaderPrefix, token, config.AllowedTools, config.ConfirmationMode.ToString()),
        PluginsPascalJsonContext.Default.McpSeedPayloadWire);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP seed '{Server}' deferred; retrying.")]
    private static partial void DebugSeedDeferred(ILogger logger, Exception error, string server);

    [LoggerMessage(Level = LogLevel.Debug, Message = "MCP seed provider '{Provider}' failed.")]
    private static partial void DebugSeedProviderFailed(ILogger logger, Exception error, string provider);
}
