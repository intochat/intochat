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

internal sealed partial class LinearSettingsRecord
{
    public bool InoOff { get; set; }
    public string[]? RememberedAllowedTools { get; set; }
}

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
        var notice = await ApplyChangeAsync(change, workspace, server, policy, p => policy = p, ct).ConfigureAwait(true);
        return Page(await ReadWorkspaceAsync(ct), await ReadServer(ct), State, policy, notice);
    }

    internal static AppSettingsPage Page((LinearConnectionView Connection, LinearTeamState Team)? workspace, McpServerState? server, LinearSettingsRecord state, string policy, string? notice)
    {
        var notices = BuildNoticesSection(policy);
        if (workspace is not { Connection.Connected: true } active)
        {
            return DisconnectedPage(notices, notice);
        }
        var sections = BuildConnectedSections(active, server, state, notices);
        var orgName = active.Connection.Organization ?? (active.Team.OrganizationName.Length > 0 ? active.Team.OrganizationName : active.Connection.ConnectionId);
        return new AppSettingsPage([.. sections], Status: $"Connected \u00b7 {orgName}", StatusTone: "ok", Notice: notice);
    }

    private async Task<string?> ApplyChangeAsync(
        AppSettingChange change, (LinearConnectionView Connection, LinearTeamState Team)? workspace, McpServerState? server, string policy, Action<string> setPolicy, CancellationToken ct)
    {
        switch (change.RowId ?? "")
        {
            case SyncRow when workspace is { } synced:
                await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, synced.Connection.ConnectionId)).Sync(ct);
                return "Synced with Linear.";
            case ProbeRow when workspace is { } probedWorkspace:
                var probed = await Brain.Get<IConnection>(LinearKeys.ConnectionId(Id.Brain, probedWorkspace.Connection.ConnectionId)).Probe();
                return $"Probed: {probed.Status}.";
            case DisconnectRow when workspace is { } gone:
                await Brain.Get<IConnection>(LinearKeys.ConnectionId(Id.Brain, gone.Connection.ConnectionId)).Disconnect();
                return "Linear is disconnected. Connect it again from the Linear app.";
            case NotifyRow when change.On is { } notify:
                await UpdatePolicyAsync(notify ? (policy == "all" ? "all" : "important") : "off", setPolicy).ConfigureAwait(true);
                return null;
            case NotifyAllRow when change.On is { } everything:
                await UpdatePolicyAsync(everything ? "all" : "important", setPolicy).ConfigureAwait(true);
                return null;
            default:
                await ApplyMcpSettingAsync(change, server, ct).ConfigureAwait(true);
                return null;
        }
    }

    private async Task UpdatePolicyAsync(string nextPolicy, Action<string> setPolicy)
    {
        setPolicy(nextPolicy);
        await WritePolicyAsync(nextPolicy).ConfigureAwait(true);
    }

    private async Task ApplyMcpSettingAsync(AppSettingChange change, McpServerState? server, CancellationToken ct)
    {
        if (server is null) { return; }
        var access = new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools);
        var applied = await McpAppSettings.ApplyAsync(change, server, access, (allowed, mode) => Brain.Get<IMcpToolConnection>(McpId)
            .Configure(new McpConnectionConfig(server.Url, server.Title, server.HeaderName, server.HeaderPrefix, allowed, mode), ct)).ConfigureAwait(true);
        if (applied is not null && applied.Value.Access != access)
        {
            await Store(new LinearSettingsRecord { InoOff = applied.Value.Access.InoOff, RememberedAllowedTools = applied.Value.Access.RememberedAllowedTools });
        }
    }

    private static AppSettingsSection BuildNoticesSection(string policy) => new("notices", "Ino notifications",
    [
        new(NotifyRow, "Tell me about Linear", AppSettingRowKind.Toggle, Detail: "New issues and comments reach your notifications; Ino follows them for you.", On: policy != "off"),
        new(NotifyAllRow, "Every change", AppSettingRowKind.Toggle, Detail: "Also every issue update and removal.", On: policy == "all", Enabled: policy != "off"),
    ]);

    private static AppSettingsPage DisconnectedPage(AppSettingsSection notices, string? notice) => new(
        [
            new AppSettingsSection("connection", "Connection",
            [
                new AppSettingRow("status", "Status", Value: "Not connected"),
                new AppSettingRow("account", "Account", AppSettingRowKind.Link, Value: "Sign in from Settings > Connections", Link: ConnectionsLink),
            ], Description: "Open the Linear app to sign in with Linear or a personal API key."),
            notices,
        ],
        Status: "Not connected", StatusTone: "neutral", Notice: notice);

    private static List<AppSettingsSection> BuildConnectedSections(
        (LinearConnectionView Connection, LinearTeamState Team) active, McpServerState? server, LinearSettingsRecord state, AppSettingsSection notices)
    {
        var conn = active.Connection;
        var team = active.Team;
        var issueCount = Math.Max(team.Issues.Length, conn.KnownIssueCount);
        var synced = (team.LastSyncedAt ?? conn.LastSyncedAt) is { } at ? $" \u00b7 synced {at:yyyy-MM-dd HH:mm} UTC" : "";
        var webhook = (team.LastWebhookAt ?? conn.LastWebhookAt) is { } hook ? $"last webhook {hook:yyyy-MM-dd HH:mm} UTC" : "polling (no webhook yet)";
        var orgName = conn.Organization ?? (team.OrganizationName.Length > 0 ? team.OrganizationName : conn.ConnectionId);
        AppSettingRow[] connection =
        [
            new("workspace", "Workspace", Value: orgName), new("viewer", "Signed in as", Value: conn.Viewer ?? ""),
            new("status", "Status", Value: $"Connected \u00b7 {issueCount} issues{synced}"), new("events", "Updates", Value: webhook),
            new("account", "Account", AppSettingRowKind.Link, Value: "Manage sign-in in Connections", Link: ConnectionsLink),
            new(SyncRow, "Sync now", AppSettingRowKind.Action), new(ProbeRow, "Re-probe", AppSettingRowKind.Action), new(DisconnectRow, "Disconnect", AppSettingRowKind.Danger),
        ];
        List<AppSettingsSection> sections = [new("connection", "Connection", connection), notices];
        if (server is { Url.Length: > 0 })
        {
            var access = new McpAppSettings.Access(state.InoOff, state.RememberedAllowedTools);
            sections.Insert(0, McpAppSettings.ToolsSection(server, access, "No Linear MCP tools discovered yet. Re-probe once Linear answers."));
            sections.Add(McpAppSettings.InoSection(server, access));
        }
        return sections;
    }

    private async Task<(LinearConnectionView Connection, LinearTeamState Team)?> ReadWorkspaceAsync(CancellationToken ct)
    {
        try
        {
            var rows = (await Brain.Get<IConnectionCatalog>().Read()).Rows.Where(static row => row.ConnectorId == LinearModule.ManifestName).ToArray();
            var row = rows.FirstOrDefault(static r => r.Status == ConnectionStatus.Connected) ?? rows.FirstOrDefault();
            if (row is null) { return null; }
            var conn = await Brain.Get<ILinearInbound>(LinearKeys.ConnectionId(Id.Brain, row.ConnectionId)).ReadConnection(ct);
            return (conn, await ReadTeamSummaryAsync(conn, ct));
        }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            WarnReadingConnection(_logger, error);
            return null;
        }
    }

    private async Task<LinearTeamState> ReadTeamSummaryAsync(LinearConnectionView conn, CancellationToken ct)
    {
        if (conn.TeamKeys is not { Length: > 0 } teamKeys)
        {
            return new LinearTeamState { OrganizationId = conn.OrganizationId ?? "", OrganizationName = conn.Organization ?? "", LastSyncedAt = conn.LastSyncedAt, LastWebhookAt = conn.LastWebhookAt };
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
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException) { WarnReadingMcp(_logger, error); return null; }
    }

    private async Task<string> ReadPolicyAsync()
    {
        try
        {
            var value = (await Brain.Get<IUserSettings>().Read()).Variables?.FirstOrDefault(static v => v.Key == NoticePolicyVariable)?.Value?.Trim().ToLowerInvariant();
            return value is "all" or "off" ? value : "important";
        }
        catch (Exception error) when (error is not OperationCanceledException) { WarnReadingPolicy(_logger, error); return "important"; }
    }

    private async Task WritePolicyAsync(string policy)
    {
        try { await Brain.Get<IUserSettings>().SetVariable(NoticePolicyVariable, policy); }
        catch (Exception error) when (error is not OperationCanceledException) { WarnWritingPolicy(_logger, error); }
    }

    private void RequirePerson()
    {
        if (Context?.Caller is not { Actor: Actor.Person } caller || !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only a person of this brain changes Linear's settings.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear connection for its settings page failed.")]
    private static partial void WarnReadingConnection(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear MCP connection for its settings page failed.")]
    private static partial void WarnReadingMcp(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Linear notice policy failed.")]
    private static partial void WarnReadingPolicy(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Writing the Linear notice policy failed.")]
    private static partial void WarnWritingPolicy(ILogger logger, Exception exception);
}
