using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Connections;

internal sealed partial class ConnectionsConnectHelper
{
    internal static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> McpAddAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, SettingsMcpAdd request, IConnectionCommands? commands, IConnectionSecretBinder? binder)
    {
        var managed = state.Connections.ManagedControls ?? SettingsRules.ManagedControls((await turn.TryReadUserSettingsAsync())?.Variables);
        return managed.Contains(SettingsControls.McpAddForm, StringComparer.Ordinal)
            ? (state, SettingsActionResult.Refused(SettingsRules.ManagedRejection("mcp-add")))
            : await ConnectAsync(domain, turn, state, "mcp", request.Name, "bearer-token", request.Url, null, commands, binder);
    }

    internal static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> McpRemoveAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, SettingsMcpRemove request, IConnectionCommands? commands)
    {
        if (Decision.Check("mcp-remove", SettingsRules.ValidateMcpServerNameRule(request.Name)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var name = request.Name!.Trim().ToLowerInvariant();
        if (turn.BrainId is { Value.Length: > 0 } brain)
        {
            if (commands is not null) { await commands.DisconnectAsync(brain, "mcp", name); }
            else
            {
                try { await turn.Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, name)).DisconnectServer(); }
                catch (Exception error) when (error is not OperationCanceledException) { turn.Log.LogDebug(error, "IMcpToolConnection.DisconnectServer failed."); }
            }
        }

        return (state with { Connections = await domain.HydrateAsync(turn, state.Connections, state.Connections.ManagedControls) }, new SettingsActionResult($"Disconnected MCP server '{name}'."));
    }

    internal static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> HandleSubmittedAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, string form,
        IReadOnlyDictionary<string, string>? values, IReadOnlyDictionary<string, string>? secretRefs,
        IConnectionCommands? commands, IConnectionSecretBinder? binder)
    {
        string? Value(string field) => values is not null && values.TryGetValue(field, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        var managed = state.Connections.ManagedControls ?? SettingsRules.ManagedControls((await turn.TryReadUserSettingsAsync())?.Variables);
        if (managed.Contains(form, StringComparer.Ordinal)) { return (state, SettingsActionResult.Refused(SettingsRules.ManagedRejection(form))); }

        return form switch
        {
            SettingsControls.GitHubPat => await ConnectGitHubAsync(domain, turn, state, Value("Repository"), Value("ConnectionSlug"), secretRefs, commands, binder),
            SettingsControls.MunclyConnect => await ConnectMunclyAsync(domain, turn, state, Value("Url"), secretRefs, commands, binder),
            SettingsControls.McpAddForm => await ConnectAsync(domain, turn, state, "mcp", Value("name"), "bearer-token", Value("url"), secretRefs?.GetValueOrDefault("token"), commands, binder, ParseConfirmationMode(Value("confirmation"))),
            _ => (state, new SettingsActionResult(state.Status)),
        };
    }

    private static Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectGitHubAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, string? rawRepo, string? rawSlug,
        IReadOnlyDictionary<string, string>? secretRefs, IConnectionCommands? commands, IConnectionSecretBinder? binder)
        => Decision.Check("connect-github-pat", SettingsRules.ValidateGitHubRepositoryRule(rawRepo)) is { } refused
            ? Task.FromResult((state, SettingsActionResult.Refused(refused.Rejection)))
            : ConnectAsync(domain, turn, state, "github", SettingsRules.NormalizeConnectionSlug(rawSlug, "main"), "pat",
                SettingsRules.NormalizeGitHubRepository(rawRepo), secretRefs?.GetValueOrDefault("PersonalAccessToken"), commands, binder);

    private static Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectMunclyAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, string? rawUrl,
        IReadOnlyDictionary<string, string>? secretRefs, IConnectionCommands? commands, IConnectionSecretBinder? binder)
    {
        var candidate = string.IsNullOrWhiteSpace(rawUrl) ? SettingsRules.DefaultMunclyCrmUrl : rawUrl.Trim();
        if (Decision.Check("connect-muncly", SettingsRules.ValidateMcpServerUrlRule(candidate)) is { } refused)
        {
            return Task.FromResult((state, SettingsActionResult.Refused(refused.Rejection)));
        }

        var trimmed = candidate.TrimEnd('/');
        var mcpUrl = trimmed.EndsWith("/api/mcp", StringComparison.OrdinalIgnoreCase) ? trimmed : $"{trimmed}/api/mcp";
        return ConnectAsync(domain, turn, state, "mcp", SettingsRules.MunclyMcpServerName, "bearer-token", mcpUrl, secretRefs?.GetValueOrDefault("BearerToken"), commands, binder);
    }

    private static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectAsync(
        ConnectionsSettingsDomain domain, SettingsTurn turn, SettingsAppState state, string connectorId, string? rawConnectionId,
        string authMethodId, string? target, string? secretRef, IConnectionCommands? commands, IConnectionSecretBinder? binder,
        McpConfirmationMode confirmationMode = McpConfirmationMode.Changes)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain) { return (state, new SettingsActionResult("Brain context is unavailable.")); }
        if (string.IsNullOrWhiteSpace(rawConnectionId)) { return (state, new SettingsActionResult("A connection name is required.")); }

        var connectionId = connectorId == "mcp" ? rawConnectionId.Trim().ToLowerInvariant() : SettingsRules.NormalizeConnectionSlug(rawConnectionId, "main");
        if (connectorId == "mcp" && Decision.Check("mcp-add", SettingsRules.ValidateMcpServerNameRule(connectionId), SettingsRules.ValidateMcpServerUrlRule(target)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        try
        {
            if (commands is not null && !(connectorId == "mcp" && string.IsNullOrWhiteSpace(secretRef)))
            {
                var result = await commands.ConnectAsync(new ConnectAccount(brain, connectorId, connectionId, authMethodId, target, secretRef));
                var refreshed = await domain.HydrateAsync(turn, state.Connections.ClearDeviceFlow(), state.Connections.ManagedControls);
                return (state with { Connections = refreshed }, new SettingsActionResult(result.Message, NavigateSection: "connections"));
            }

            await ConnectDirectAsync(turn, brain, connectorId, connectionId, authMethodId, target, secretRef, binder, confirmationMode);
            var now = await domain.HydrateAsync(turn, state.Connections.ClearDeviceFlow(), state.Connections.ManagedControls);
            var msg = connectorId == "mcp" ? $"Connected MCP server '{connectionId}'." : $"Connected {connectorId}/{connectionId}.";
            return (state with { Connections = now }, new SettingsActionResult(msg, NavigateSection: "connections"));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            turn.Log.LogWarning(error, "Connecting {Connector}/{Connection} failed.", connectorId, connectionId);
            var msg = $"Could not connect {connectorId}/{connectionId}: {error.Message}";
            var refreshed = await domain.HydrateAsync(turn, state.Connections, state.Connections.ManagedControls);
            return (state with { Connections = refreshed with { DeviceFlowStatus = msg } }, new SettingsActionResult(msg, NavigateSection: "connections"));
        }
    }

    private static async Task ConnectDirectAsync(
        SettingsTurn turn, BrainId brain, string connectorId, string connectionId, string authMethodId, string? target, string? secretRef, IConnectionSecretBinder? binder,
        McpConfirmationMode confirmationMode = McpConfirmationMode.Changes)
    {
        var key = ConnectionKeys.For(brain.Value, connectorId, connectionId);
        if (connectorId == "github" && authMethodId == "pat")
        {
            if (binder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
            if (string.IsNullOrWhiteSpace(secretRef)) { throw new InvalidOperationException("The Personal Access Token is required."); }
            var metadata = new Dictionary<string, string>(StringComparer.Ordinal) { ["auth_kind"] = "pat", ["repository"] = target ?? "" };
            await binder.BindGrantAsync(brain, connectorId, key, authMethodId, secretRef, target, "issues:write,pull_requests:write,contents:write,metadata:read", metadata, probe: false);
            return;
        }

        if (connectorId == "mcp")
        {
            var url = target ?? throw new InvalidOperationException("A Streamable HTTP MCP server URL is required.");
            if (!string.IsNullOrWhiteSpace(secretRef))
            {
                if (binder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
                await binder.BindBearerEndpointAsync(brain, connectorId, key, url, connectionId, secretRef, probe: true);
                return;
            }

            await turn.Brain.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, connectionId))
                .ConnectServer(new McpConnectionConfig(url, connectionId, ConfirmationMode: confirmationMode));
            return;
        }

        if (binder is null) { throw new InvalidOperationException("Connection secret binder is unavailable."); }
        if (string.IsNullOrWhiteSpace(secretRef)) { throw new InvalidOperationException("A credential value is required."); }
        await binder.BindAsync(brain, connectorId, key, authMethodId, secretRef);
    }

    private static McpConfirmationMode ParseConfirmationMode(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "none" => McpConfirmationMode.None,
        "session" or "oncepersession" => McpConfirmationMode.OncePerSession,
        "every" or "everycall" => McpConfirmationMode.EveryCall,
        _ => McpConfirmationMode.Changes,
    };
}