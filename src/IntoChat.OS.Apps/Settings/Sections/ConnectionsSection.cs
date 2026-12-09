using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Connected accounts, tool servers and paired PCs. Each kind of connection has one row model.</summary>
internal sealed class ConnectionsSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["connections"];

    public Node Render(string pageId, SettingsContext context)
    {
        var subPage = context.App.SubPage;
        return SettingsPageRenderer.Render(
            string.IsNullOrWhiteSpace(subPage) ? ConnectionsPage(context) : DetailPage(context, subPage.Trim()),
            context);
    }

    private static SettingsPageModel ConnectionsPage(SettingsContext context)
    {
        var state = context.App.Connections;
        var active = (state.ActiveConnections ?? [])
            .OrderBy(static c => c.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var accounts = active.Where(static c => !string.Equals(c.ConnectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase)).ToArray();
        var connectedCount = accounts.Count(static c => c.Status == ConnectionStatus.Connected);
        var offers = state.AvailableConnectors is { Length: > 0 } ? state.AvailableConnectors : ConnectionsSettingsDomain.DefaultConnectorOffers;

        var accountRows = accounts.Select(AccountRow).ToList();
        var groups = new List<SettingsGroupModel>
        {
            new("active", "Active Connections",
                accountRows.Count > 0
                    ? accountRows
                    : [new SettingsRowModel("conn:none", "No external connections yet", "Connect a service below.")],
                Trailing: _ => StatusPill(connectedCount > 0 ? StatusKind.Done : StatusKind.Idle, $"{connectedCount} active connection(s)"),
                Description: "Live accounts projected from IConnectionCatalog"),
            new("mcp-servers", "MCP tool servers",
                ToolServerRows(state, active),
                Description: "Streamable HTTP MCP servers whose tools reach Ino"),
            new("devices", "Devices",
                DeviceRows(context),
                Description: "Windows PCs enrolled in this brain; link or revoke them on Devices"),
        };

        groups.Add(GitHubGroup(state));

        groups.Add(new SettingsGroupModel("muncly", "Muncly CRM",
        [
            new SettingsRowModel("conn:muncly-form", "Muncly CRM workspace",
                "Connect your Muncly CRM workspace and MCP tools on connection/mcp/muncly-crm",
                Below: ctx => SettingsControls.MunclyConnectForm(ctx.Children, state)),
        ]));

        var oauthOffers = offers
            .Where(static o => !string.Equals(o.Id, "github", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(o.Id, "muncly", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(o.Id, "mcp", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (oauthOffers.Length > 0)
        {
            groups.Add(new SettingsGroupModel("oauth", "Cloud Services (OAuth)",
                oauthOffers.Select(offer => OAuthRow(offer, accounts)).ToList(),
                Description: "Authorize Google Drive, Gmail, Salesforce, and other catalog connectors"));
        }

        groups.Add(new SettingsGroupModel("mcp-add", "Add Authenticated MCP Server",
        [
            new SettingsRowModel("conn:mcp-add-form", "Streamable HTTP MCP server",
                "Connect any Streamable HTTP MCP server with an optional Bearer token sealed in your vault",
                Below: ctx => SettingsControls.McpAddFormControl(ctx.Children, state)),
        ]));

        return new SettingsPageModel(
            "connections",
            "Connections",
            "Catalog-driven external accounts, GitHub, Muncly CRM, and authenticated MCP servers.",
            groups,
            Trailing: _ => Button("Refresh", Icons.RefreshCw)
                .Key("conn:refresh")
                .Small()
                .Sends(new SettingsRefreshConnections()));
    }

    private static SettingsRowModel AccountRow(SettingsConnectionRow connection)
    {
        var statusKind = connection.Status switch
        {
            ConnectionStatus.Connected => StatusKind.Done,
            ConnectionStatus.Expired => StatusKind.NeedsYou,
            ConnectionStatus.Failing => StatusKind.Error,
            _ => StatusKind.Idle,
        };
        var statusLabel = connection.Status switch
        {
            ConnectionStatus.Connected when connection.ToolCount > 0 => $"Connected · {connection.ToolCount} tools",
            ConnectionStatus.Connected => "Connected",
            ConnectionStatus.Expired => "Expired",
            ConnectionStatus.Failing => string.IsNullOrWhiteSpace(connection.Detail) ? "Failing" : $"Failing · {connection.Detail}",
            _ => "Disconnected",
        };
        var subtitle = !string.IsNullOrWhiteSpace(connection.Account)
            ? connection.Account!
            : !string.IsNullOrWhiteSpace(connection.Endpoint) ? connection.Endpoint! : connection.Key;

        return new SettingsRowModel(
            $"conn:active:{connection.ConnectorId}:{connection.ConnectionId}",
            connection.DisplayName,
            subtitle,
            Control: _ => HStack(Space.Sm)[
                StatusPill(statusKind, statusLabel),
                Button("Probe", Icons.RefreshCw)
                    .Key($"conn:probe:{connection.ConnectorId}:{connection.ConnectionId}")
                    .Small()
                    .Sends(new SettingsProbeConnection(connection.ConnectorId, connection.ConnectionId)),
                DangerButton("Disconnect", Icons.Trash2)
                    .Key($"conn:disconnect:{connection.ConnectorId}:{connection.ConnectionId}")
                    .Small()
                    .Sends(new SettingsDisconnectConnection(connection.ConnectorId, connection.ConnectionId))
            ]);
    }

    // A tool server is listed once: the catalog's MCP section and the live connection row are the same server.
    private static List<SettingsRowModel> ToolServerRows(ConnectionsSettingsState state, SettingsConnectionRow[] active)
    {
        var servers = new Dictionary<string, (McpServerRow Row, bool Catalog)>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in state.McpServers ?? [])
        {
            if (!string.IsNullOrWhiteSpace(server.Name)) { servers[server.Name] = (server, true); }
        }
        foreach (var connection in active.Where(static c => string.Equals(c.ConnectorId, IMcpToolConnection.TypeName, StringComparison.OrdinalIgnoreCase)))
        {
            if (string.IsNullOrWhiteSpace(connection.ConnectionId) || servers.ContainsKey(connection.ConnectionId)) { continue; }
            servers[connection.ConnectionId] = (new McpServerRow(
                connection.ConnectionId,
                connection.DisplayName,
                connection.Account ?? connection.Endpoint ?? "",
                connection.Status == ConnectionStatus.Connected,
                connection.ToolCount,
                connection.Status switch
                {
                    ConnectionStatus.Connected => null,
                    ConnectionStatus.Failing => connection.Detail,
                    _ => string.IsNullOrWhiteSpace(connection.Detail) ? "Disconnected" : connection.Detail,
                }), false);
        }

        if (servers.Count == 0)
        {
            return [new SettingsRowModel("mcp:none", "No MCP servers configured yet.")];
        }

        return
        [
            .. servers.Values
                .OrderBy(static s => s.Row.Name, StringComparer.Ordinal)
                .Select(server => new SettingsRowModel(
                    $"mcp:row:{server.Row.Name}",
                    string.IsNullOrWhiteSpace(server.Row.Title) ? server.Row.Name : server.Row.Title,
                    server.Row.Url,
                    Control: _ => HStack(Space.Sm)[
                        StatusPill(
                            server.Row.Connected ? StatusKind.Done : !string.IsNullOrWhiteSpace(server.Row.Error) ? StatusKind.Error : StatusKind.Idle,
                            server.Row.Connected
                                ? server.Catalog ? $"Connected · {server.Row.ToolCount} tool(s)" : $"Connected · {server.Row.ToolCount} tools"
                                : !string.IsNullOrWhiteSpace(server.Row.Error) ? server.Row.Error! : "Disconnected"),
                        DangerButton("Remove", Icons.Trash2)
                            .Key($"mcp:{server.Row.Name}")
                            .Small()
                            .Sends(new SettingsMcpRemove(server.Row.Name))
                    ])),
        ];
    }

    private static List<SettingsRowModel> DeviceRows(SettingsContext context)
    {
        var devices = context.App.Devices.EnrolledDevices ?? [];
        var rows = devices.Select(device => new SettingsRowModel(
            $"conn:device:{device.MachineId}",
            device.DeviceName,
            device.LastHeartbeatAt is { } heartbeat ? $"Last seen · {heartbeat.UtcDateTime:HH:mm:ss} UTC" : null,
            Control: _ => HStack(Space.Sm)[
                StatusPill(
                    device.Revoked ? StatusKind.Error : device.Online ? StatusKind.Done : StatusKind.Idle,
                    device.Revoked ? "Revoked" : device.Online ? "Online" : "Offline"),
                Button("Manage", "monitor")
                    .Key($"conn:device-manage:{device.MachineId}")
                    .Small()
                    .Sends(new SettingsNavigate("general", "devices"))
                    .ToNode()
            ])).ToList();

        rows.Add(new SettingsRowModel("conn:devices", devices.Length > 0 ? "Manage paired PCs" : "No paired PCs in view",
            devices.Length > 0
                ? "Link a new PC or revoke one on Devices."
                : "Open Devices to link this PC or see the cloud brain's enrolled PCs.",
            Control: _ => Button("Devices", "monitor")
                .Key("conn:open-devices")
                .Small()
                .Sends(new SettingsNavigate("general", "devices"))));
        return rows;
    }

    private static SettingsGroupModel GitHubGroup(ConnectionsSettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("conn:github:device-flow", "GitHub Device Flow", "Sign in with GitHub; the brain registers its own webhook.",
                Control: _ => PrimaryButton("Sign in with GitHub (Device Flow)", "log-in")
                    .Key("settings:github:device-flow-start")
                    .Small()
                    .Sends(new SettingsStartDeviceFlow("github", "main")),
                Below: ctx => !string.IsNullOrWhiteSpace(ctx.App.Connections.DeviceFlowUserCode)
                    ? VStack(Space.Xs)[
                        HStack(Space.Sm)[
                            StatusPill(StatusKind.NeedsYou, $"Code: {ctx.App.Connections.DeviceFlowUserCode}"),
                            Button("Open github.com/login/device ↗", "external-link")
                                .Key("settings:github:device-flow-open")
                                .Small()
                                .WithIntent(IntentKind.OpenWindow, ctx.App.Connections.DeviceFlowVerificationUri ?? "https://github.com/login/device"),
                            PrimaryButton("Complete Sign-In", Icons.Check)
                                .Key("settings:github:device-flow-complete")
                                .Small()
                                .Sends(new SettingsCompleteDeviceFlow(ctx.App.Connections.DeviceFlowId ?? ""))
                        ],
                        !string.IsNullOrWhiteSpace(ctx.App.Connections.DeviceFlowStatus) ? MutedText(ctx.App.Connections.DeviceFlowStatus!).ToNode() : null
                    ].ToNode()
                    : !string.IsNullOrWhiteSpace(ctx.App.Connections.DeviceFlowStatus) ? MutedText(ctx.App.Connections.DeviceFlowStatus!).ToNode() : null),
        };
        if (state.WebhooksTunnelOn is { } tunnelOn)
        {
            rows.Add(new SettingsRowModel("conn:github:tunnel", "Webhook tunnel",
                Below: ctx => WebhooksTunnelSwitch(ctx, state, tunnelOn)));
        }
        rows.Add(new SettingsRowModel("conn:github:pat", "Fine-Grained PAT",
            Below: ctx => SettingsControls.GitHubPatForm(ctx.Children, state)));

        return new SettingsGroupModel("github", "GitHub", rows,
            Description: "Sign in with GitHub (Device Flow) or connect a repository via Fine-Grained PAT; the brain registers its own webhook");
    }

    // On by default (the owner's decision): a public tunnel (cloudflared) to this machine's hooks listener, never its edge, so
    // GitHub and Linear can deliver live updates. Switched off, connections still catch up after each start.
    private static Node WebhooksTunnelSwitch(SettingsContext context, ConnectionsSettingsState state, bool isOn)
    {
        const string label = "Live GitHub and Linear updates through a public tunnel";
        var managed = state.WebhooksTunnelManaged || state.IsManaged(SettingsControls.WebhooksTunnel);
        var shown = managed ? $"{label} (managed)" : state.WebhooksTunnelOwner ? label : $"{label} (this PC's owner only)";
        return VStack(Space.Xs)[
            context.Children.ToggleSwitch(SettingsControls.WebhooksTunnel,
                new ToggleSwitchProps(
                    shown,
                    IsEnabled: !managed && state.WebhooksTunnelOwner,
                    AutomationName: label,
                    IsOn: isOn,
                    OnChange: Sends(new SettingsSetToggle(SettingsControls.WebhooksTunnel, isOn)))),
            MutedText("Opens a cloudflared tunnel to this PC's webhook listener only. Off: connections catch up after each start.")
        ];
    }

    private static SettingsRowModel OAuthRow(SettingsConnectorOffer offer, SettingsConnectionRow[] active)
    {
        var existing = active.FirstOrDefault(c => string.Equals(c.ConnectorId, offer.Id, StringComparison.OrdinalIgnoreCase));
        var isConnected = existing?.Status == ConnectionStatus.Connected;
        return new SettingsRowModel(
            $"conn:offer:{offer.Id}",
            offer.DisplayName,
            string.Join(", ", offer.AuthMethods),
            Control: _ => HStack(Space.Sm)[
                StatusPill(isConnected ? StatusKind.Done : StatusKind.Idle, isConnected ? "Connected" : "Not connected"),
                PrimaryButton(isConnected ? "Reconnect" : "Connect OAuth", "plug")
                    .Key($"conn:oauth:{offer.Id}")
                    .Small()
                    .WithIntent(IntentKind.OpenWindow, $"/connections/login/{offer.Id}")
            ]);
    }

    private static SettingsPageModel DetailPage(SettingsContext context, string subPage)
    {
        var matched = (context.App.Connections.ActiveConnections ?? []).FirstOrDefault(c =>
            string.Equals(c.ConnectorId, subPage, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.ConnectionId, subPage, StringComparison.OrdinalIgnoreCase)
            || string.Equals(c.Key, subPage, StringComparison.OrdinalIgnoreCase));
        var heading = $"ConnectionPage · {subPage}";
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["Connector", matched?.ConnectorId ?? subPage],
            ["Neuron URI", $"neuron://local/{matched?.Key ?? $"connection/{subPage}"}"],
            ["Status", matched?.Status.ToString() ?? "Not connected"],
            ["Account", matched?.Account ?? "Not configured"],
        ];

        return new SettingsPageModel(
            $"detail-conn-{subPage}",
            heading,
            "Live connection status, endpoint, and capability bindings.",
            [
                new SettingsGroupModel("details", $"Connections / {subPage}",
                [
                    new SettingsRowModel("details:table", heading,
                        Custom: new SettingsCustomField(_ => Table(heading, ["Property", "Value"], rows))),
                ]),
            ],
            BackLabel: "Back to Connections",
            Back: _ => Sends(new SettingsGoBack()));
    }
}

public sealed record SettingsConnectionRow(
    string Key,
    string ConnectorId,
    string ConnectionId,
    string DisplayName,
    ConnectionStatus Status,
    string? Account = null,
    int ToolCount = 0,
    string? Endpoint = null,
    DateTimeOffset? LastProbedAt = null,
    string? Detail = null);

public sealed record McpServerRow(
    string Name,
    string Title,
    string Url,
    bool Connected,
    int ToolCount,
    string? Error = null);

public sealed record SettingsConnectorOffer(
    string Id,
    string DisplayName,
    string[] AuthMethods,
    string ExternalSystem);

public sealed record ConnectionsSettingsState(
    string Section = "connections",
    string? SubPage = null,
    SettingsConnectionRow[]? ActiveConnections = null,
    SettingsConnectorOffer[]? AvailableConnectors = null,
    McpServerRow[]? McpServers = null,
    IReadOnlyList<string>? FriendGrants = null,
    string[]? ManagedControls = null,
    bool? WebhooksTunnelOn = null,
    bool WebhooksTunnelManaged = false,
    bool WebhooksTunnelOwner = false)
{
    public bool IsManaged(string control) => (ManagedControls ?? []).Contains(control, StringComparer.Ordinal);

    public ConnectionsSettingsState() : this("connections") { }

    [JsonIgnore] public string? DeviceFlowId { get; init; }
    [JsonIgnore] public string? DeviceFlowUserCode { get; init; }
    [JsonIgnore] public string? DeviceFlowVerificationUri { get; init; }
    [JsonIgnore] public string? DeviceFlowStatus { get; init; }

    [Invariant("Active connection keys are non-empty and unique."), JsonIgnore]
    public bool ValidConnectionsInvariant =>
        (ActiveConnections ?? []).All(static c => !string.IsNullOrWhiteSpace(c.Key))
        && (ActiveConnections ?? []).Select(static c => c.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == (ActiveConnections ?? []).Length;

    [IgnoreExplore]
    public ConnectionsSettingsState ClearDeviceFlow(string? status = null) => this with
    {
        DeviceFlowId = null,
        DeviceFlowUserCode = null,
        DeviceFlowVerificationUri = null,
        DeviceFlowStatus = status,
    };

    [IgnoreExplore]
    public ConnectionsSettingsState UpsertConnection(SettingsConnectionRow row)
    {
        var map = (ActiveConnections ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Key)).ToDictionary(static r => r.Key, StringComparer.OrdinalIgnoreCase);
        map[row.Key] = row;
        return this with { ActiveConnections = [.. map.Values.OrderBy(static r => r.Key, StringComparer.OrdinalIgnoreCase)] };
    }

    [IgnoreExplore]
    public ConnectionsSettingsState UpsertMcp(McpServerRow row)
    {
        var map = (McpServers ?? []).Where(static r => !string.IsNullOrWhiteSpace(r.Name)).ToDictionary(static r => r.Name, StringComparer.OrdinalIgnoreCase);
        map[row.Name] = row;
        return this with { McpServers = [.. map.Values.OrderBy(static r => r.Name, StringComparer.Ordinal)] };
    }

    [IgnoreExplore]
    public ConnectionsSettingsState ApplyManualRegistration(string? connectionKey, string? friendApp)
    {
        var active = (ActiveConnections ?? []).ToList();
        if (!string.IsNullOrWhiteSpace(connectionKey))
        {
            var trimmedKey = connectionKey.Trim();
            if (!active.Any(c => string.Equals(c.Key, trimmedKey, StringComparison.OrdinalIgnoreCase)))
            {
                var norm = trimmedKey.Trim('/');
                var idx = norm.IndexOf("/connection/", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0) { norm = norm[(idx + "/connection/".Length)..]; }
                else if (norm.StartsWith("connection/", StringComparison.OrdinalIgnoreCase)) { norm = norm["connection/".Length..]; }
                var parts = norm.Split('/', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var (cid, connId) = parts.Length == 2 ? (parts[0], parts[1]) : (norm, "main");
                active.Add(new SettingsConnectionRow(trimmedKey, cid, connId, trimmedKey, ConnectionStatus.Connected));
            }
        }

        var grants = (FriendGrants ?? []).ToList();
        if (!string.IsNullOrWhiteSpace(friendApp))
        {
            var entry = $"sdk -> {friendApp.Trim()} ({(string.IsNullOrWhiteSpace(connectionKey) ? "storage@1" : connectionKey.Trim())})";
            if (!grants.Contains(entry, StringComparer.Ordinal)) { grants.Add(entry); }
        }

        return this with { ActiveConnections = [.. active.OrderBy(static c => c.Key, StringComparer.OrdinalIgnoreCase)], FriendGrants = grants };
    }
}
