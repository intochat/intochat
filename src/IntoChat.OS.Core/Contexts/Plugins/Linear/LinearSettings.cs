using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear;

// What Settings > Apps > Linear remembers beyond the connections: the MCP tool selection to restore when Ino is let back in.
internal sealed partial class LinearSettingsRecord
{
    public bool InoOff { get; set; }
    public string[]? RememberedAllowedTools { get; set; }
}

// Linear's page under Settings > Apps: the workspace connection (status, sync, re-probe, disconnect, a link to Connections), the
// Linear MCP tools on connection/mcp/linear with a switch each, Ino's access, and what Ino tells the person about Linear
// (the ino.notices.linear variable Ino's notice follower reads).
[Neuron(TypeName)]
internal sealed partial class LinearSettings(ILogger<LinearSettings>? logger = null) : Neuron<LinearSettingsRecord>, IAppSettings
{
    public const string TypeName = IAppSettings.TypePrefix + LinearModule.ManifestName;
    public const string NoticePolicyVariable = "ino.notices.linear";
    public const string SyncRow = "sync";
    public const string ProbeRow = "probe";
    public const string DisconnectRow = "disconnect";
    public const string NotifyRow = "notify";
    public const string NotifyAllRow = "notify-all";
    public const string ConnectionsLink = "os://window/settings?section=connections";

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearSettings>.Instance;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear connection for its settings page.")]
    private static partial void Warn_Reading_the_Linear_connection_for_it(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear MCP connection for its settings page.")]
    private static partial void Warn_Reading_the_Linear_MCP_connection_fo(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear notice policy.")]
    private static partial void Warn_Reading_the_Linear_notice_policy(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing the Linear notice policy.")]
    private static partial void Warn_Writing_the_Linear_notice_policy(ILogger logger, Exception exception);

    private NeuronId McpId => IMcpToolConnection.NeuronIdOf(Id.Brain, LinearModule.ManifestName);

    public async Task<AppSettingsPage> Read(CancellationToken ct = default)
        => Page(await ReadWorkspaceAsync(ct), await ReadServer(ct), State, await ReadPolicyAsync(), notice: null);

    public async Task<AppSettingsPage> Apply(AppSettingChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        RequirePerson();
        var workspace = await ReadWorkspaceAsync(ct);
        var server = await ReadServer(ct);
        var policy = await ReadPolicyAsync();
        string? notice = null;
        switch (change.RowId ?? "")
        {
            case SyncRow when workspace is { } synced:
                await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, synced.Connection.ConnectionId)).Sync(ct);
                notice = "Synced with Linear.";
                break;

            case ProbeRow when workspace is { } probedWorkspace:
                var probed = await Brain.Get<IConnection>(LinearKeys.ConnectionId(Id.Brain, probedWorkspace.Connection.ConnectionId)).Probe();
                notice = $"Probed: {probed.Status}.";
                break;

            case DisconnectRow when workspace is { } gone:
                await Brain.Get<IConnection>(LinearKeys.ConnectionId(Id.Brain, gone.Connection.ConnectionId)).Disconnect();
                notice = "Linear is disconnected. Connect it again from the Linear app.";
                break;

            case NotifyRow when change.On is { } notify:
                policy = notify ? (policy == "all" ? "all" : "important") : "off";
                await WritePolicyAsync(policy);
                break;

            case NotifyAllRow when change.On is { } everything:
                policy = everything ? "all" : "important";
                await WritePolicyAsync(policy);
                break;

            default:
                if (server is not null
                    && await McpAppSettings.ApplyAsync(change, server, new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools),
                        (allowed, mode) => Brain.Get<IMcpToolConnection>(McpId).Configure(
                            new McpConnectionConfig(server.Url, server.Title, server.HeaderName, server.HeaderPrefix, allowed, mode), ct)) is { } applied)
                {
                    server = applied.Server;
                    if (applied.Access != new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools))
                    {
                        await Store(new LinearSettingsRecord { InoOff = applied.Access.InoOff, RememberedAllowedTools = applied.Access.RememberedAllowedTools });
                    }
                }
                break;
        }

        return Page(await ReadWorkspaceAsync(ct), await ReadServer(ct), State, policy, notice);
    }

    internal static AppSettingsPage Page((LinearConnectionView Connection, LinearTeamState Team)? workspace, McpServerState? server, LinearSettingsRecord state, string policy, string? notice)
    {
        AppSettingsSection notices = new("notices", "Ino notifications",
        [
            new(NotifyRow, "Tell me about Linear", AppSettingRowKind.Toggle,
                Detail: "New issues and comments reach your notifications; Ino follows them for you.", On: policy != "off"),
            new(NotifyAllRow, "Every change", AppSettingRowKind.Toggle,
                Detail: "Also every issue update and removal.", On: policy == "all", Enabled: policy != "off"),
        ]);

        if (workspace is not { Connection.Connected: true } active)
        {
            return new AppSettingsPage(
                [
                    new AppSettingsSection("connection", "Connection",
                    [
                        new AppSettingRow("status", "Status", Value: "Not connected"),
                        new AppSettingRow("account", "Account", AppSettingRowKind.Link, Value: "Sign in from Settings > Connections", Link: ConnectionsLink),
                    ], Description: "Open the Linear app to sign in with Linear or a personal API key."),
                    notices,
                ],
                Status: "Not connected",
                StatusTone: "neutral",
                Notice: notice);
        }

        var conn = active.Connection;
        var team = active.Team;
        var issueCount = Math.Max(team.Issues.Length, conn.KnownIssueCount);
        var lastSyncedAt = team.LastSyncedAt ?? conn.LastSyncedAt;
        var lastWebhookAt = team.LastWebhookAt ?? conn.LastWebhookAt;

        var synced = lastSyncedAt is { } at ? $" · synced {at:yyyy-MM-dd HH:mm} UTC" : "";
        var webhook = lastWebhookAt is { } hook ? $"last webhook {hook:yyyy-MM-dd HH:mm} UTC" : "polling (no webhook yet)";
        var orgName = conn.Organization ?? (team.OrganizationName.Length > 0 ? team.OrganizationName : conn.ConnectionId);
        AppSettingRow[] connection =
        [
            new("workspace", "Workspace", Value: orgName),
            new("viewer", "Signed in as", Value: conn.Viewer ?? ""),
            new("status", "Status", Value: $"Connected · {issueCount} issues{synced}"),
            new("events", "Updates", Value: webhook),
            new("account", "Account", AppSettingRowKind.Link, Value: "Manage sign-in in Connections", Link: ConnectionsLink),
            new(SyncRow, "Sync now", AppSettingRowKind.Action),
            new(ProbeRow, "Re-probe", AppSettingRowKind.Action),
            new(DisconnectRow, "Disconnect", AppSettingRowKind.Danger),
        ];

        List<AppSettingsSection> sections = [new("connection", "Connection", connection), notices];
        if (server is { Url.Length: > 0 })
        {
            var access = new McpAppSettings.Access(state.InoOff, state.RememberedAllowedTools);
            sections.Insert(0, McpAppSettings.ToolsSection(server, access, "No Linear MCP tools discovered yet. Re-probe once Linear answers."));
            sections.Add(McpAppSettings.InoSection(server, access));
        }

        return new AppSettingsPage([.. sections],
            Status: $"Connected · {orgName}",
            StatusTone: "ok",
            Notice: notice);
    }

    private async Task<(LinearConnectionView Connection, LinearTeamState Team)?> ReadWorkspaceAsync(CancellationToken ct)
    {
        try
        {
            var rows = (await Brain.Get<IConnectionCatalog>().Read()).Rows
                .Where(static row => row.ConnectorId == LinearModule.ManifestName)
                .ToArray();
            var row = rows.FirstOrDefault(static r => r.Status == ConnectionStatus.Connected) ?? rows.FirstOrDefault();
            if (row is null) { return null; }

            var conn = await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, row.ConnectionId)).ReadConnection(ct);
            var team = await ReadTeamSummaryAsync(conn, ct);
            return (conn, team);
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Warn_Reading_the_Linear_connection_for_it(_logger, error);
            return null;
        }
    }

    private async Task<LinearTeamState> ReadTeamSummaryAsync(LinearConnectionView conn, CancellationToken ct)
    {
        if (conn.TeamKeys is not { Length: > 0 } teamKeys)
        {
            return new LinearTeamState
            {
                OrganizationId = conn.OrganizationId ?? "",
                OrganizationName = conn.Organization ?? "",
                LastSyncedAt = conn.LastSyncedAt,
                LastWebhookAt = conn.LastWebhookAt,
            };
        }

        var states = await LinearTwinSupport.ReadTeamStatesAsync(Brain, teamKeys, ct);

        return new LinearTeamState
        {
            OrganizationId = states.Select(static s => s.OrganizationId).FirstOrDefault(static id => !string.IsNullOrWhiteSpace(id)) ?? conn.OrganizationId ?? "",
            OrganizationName = states.Select(static s => s.OrganizationName).FirstOrDefault(static n => !string.IsNullOrWhiteSpace(n)) ?? conn.Organization ?? "",
            Issues = [.. states.SelectMany(static s => s.Issues)],
            LastSyncedAt = states.Select(static s => s.LastSyncedAt).Where(static d => d.HasValue).Max() ?? conn.LastSyncedAt,
            LastWebhookAt = states.Select(static s => s.LastWebhookAt).Where(static d => d.HasValue).Max() ?? conn.LastWebhookAt,
        };
    }

    private async Task<McpServerState?> ReadServer(CancellationToken ct)
    {
        try { return await Brain.Get<IMcpToolConnection>(McpId).ReadState(ct); }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Warn_Reading_the_Linear_MCP_connection_fo(_logger, error);
            return null;
        }
    }

    private async Task<string> ReadPolicyAsync()
    {
        try
        {
            var value = (await Brain.Get<IUserSettings>().Read()).Variables?
                .FirstOrDefault(static v => v.Key == NoticePolicyVariable)?.Value?.Trim().ToLowerInvariant();
            return value is "all" or "off" ? value : "important";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Reading_the_Linear_notice_policy(_logger, error);
            return "important";
        }
    }

    private async Task WritePolicyAsync(string policy)
    {
        try
        {
            await Brain.Get<IUserSettings>().SetVariable(NoticePolicyVariable, policy);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_Writing_the_Linear_notice_policy(_logger, error);
        }
    }

    // An app's page changes what Ino may do, so only the person changes it: never Ino, never another app.
    private void RequirePerson()
    {
        if (Context?.Caller is not { Actor: Actor.Person } caller || !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only a person of this brain changes Linear's settings.");
        }
    }
}
