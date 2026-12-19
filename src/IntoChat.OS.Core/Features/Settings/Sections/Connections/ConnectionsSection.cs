using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

/// <summary>Accounts, tool servers and paired PCs. One row model, one projection.</summary>
internal sealed class ConnectionsSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["connections"];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(ConnectionsPage(context), context);

    private static SettingsPageModel ConnectionsPage(SettingsContext context)
    {
        var state = context.App.Connections;
        var accounts = (state.Rows ?? []).Where(static row => row.Kind == ConnectionKind.Account).ToArray();
        var tools = (state.Rows ?? []).Where(static row => row.Kind == ConnectionKind.ToolServer).ToArray();
        var connectedCount = accounts.Count(static row => row.Status == ConnectionStatus.Connected);
        var offers = (state.Offers ?? [])
            .Where(static offer => offer.ExistingStatus != ConnectionStatus.Connected)
            .Where(static offer => offer.AuthMethods.Any(static method => string.Equals(method.Kind, "oauth", StringComparison.Ordinal)))
            .Where(static offer => offer.Id is not ("github" or "muncly" or "mcp"))
            .ToArray();

        var groups = new List<SettingsGroupModel>
        {
            new("accounts", "Accounts",
                accounts.Length > 0
                    ? [.. accounts.Select(AccountRow)]
                    : [new SettingsRowModel("conn:none", "No accounts connected yet", "Connect a service below.")],
                Trailing: _ => StatusPill(connectedCount > 0 ? StatusKind.Done : StatusKind.Idle, $"{connectedCount} connected"),
                Description: "External accounts this brain holds, with their sealed credential"),
            new("tools", "Tool servers",
                tools.Length > 0
                    ? [.. tools.Select(ToolServerRow)]
                    : [new SettingsRowModel("mcp:none", "No MCP servers configured yet.")],
                Description: "Streamable HTTP MCP servers whose tools reach Ino"),
            new("devices", "Devices",
                DeviceRows(context),
                Description: "Windows PCs enrolled in this brain; link or revoke them on Devices"),
        };

        if (offers.Length > 0)
        {
            groups.Add(new SettingsGroupModel("cloud", "Cloud accounts",
                [.. offers.Select(OfferRow)],
                Description: "Sign in to another service this deployment offers"));
        }

        groups.Add(GitHubGroup(state));
        groups.Add(new SettingsGroupModel("muncly", "Muncly CRM",
        [
            new SettingsRowModel("conn:muncly-form", "Muncly CRM workspace",
                "Connect your Muncly CRM workspace and MCP tools on connection/mcp/muncly-crm",
                Below: ctx => SettingsControls.MunclyConnectForm(ctx.Children, state)),
        ]));
        groups.Add(new SettingsGroupModel("mcp-add", "Add Authenticated MCP Server",
        [
            new SettingsRowModel("conn:mcp-add-form", "Streamable HTTP MCP server",
                "Connect any Streamable HTTP MCP server with an optional Bearer token sealed in your vault",
                Below: ctx => SettingsControls.McpAddFormControl(ctx.Children, state)),
        ]));

        var deviceCount = (context.App.Devices.EnrolledDevices ?? []).Length;
        var summaryField = new SettingsCustomField(_ => Grid(3, Space.Sm)[
            MetricTile("conn-accounts-kpi", "settings", "Connected Accounts", $"{connectedCount}", delta: $"{accounts.Length} total", deltaTone: connectedCount > 0 ? "done" : "neutral", statusLabel: connectedCount > 0 ? "Active" : "None", statusTone: connectedCount > 0 ? "done" : "neutral"),
            MetricTile("conn-tools-kpi", "settings", "MCP Tool Servers", $"{tools.Length}", delta: "Streamable HTTP", deltaTone: tools.Length > 0 ? "done" : "neutral", statusLabel: tools.Length > 0 ? "Mounted" : "None", statusTone: tools.Length > 0 ? "done" : "neutral"),
            MetricTile("conn-devices-kpi", "settings", "Enrolled PCs", $"{deviceCount}", delta: "Local compute & files", deltaTone: deviceCount > 0 ? "done" : "neutral", statusLabel: deviceCount > 0 ? "Paired" : "None", statusTone: deviceCount > 0 ? "done" : "neutral")
        ].ToNode());

        return new SettingsPageModel(
            "connections",
            "Connections",
            "Accounts, tool servers and devices this brain holds.",
            groups,
            Trailing: _ => SoftButton("Refresh", Icons.RefreshCw)
                .Key("conn:refresh")
                .Small()
                .Sends(new SettingsRefreshConnections()),
            Leading: [summaryField]);
    }

    private static SettingsRowModel AccountRow(ConnectionRow row)
    {
        var (statusKind, statusLabel) = Status(row);
        return new SettingsRowModel(
            $"conn:row:{row.Key}",
            row.DisplayName,
            row.Subtitle,
            Control: _ => OverflowSafeActionRow(
            [
                StatusPill(statusKind, statusLabel),
                SoftButton("Probe", Icons.RefreshCw)
                    .Key($"conn:probe:{row.ConnectorId}:{row.ConnectionId}")
                    .Small()
                    .Sends(new SettingsProbeConnection(row.ConnectorId, row.ConnectionId))
                    .ToNode(),
                DangerButton("Disconnect", Icons.Trash2)
                    .Key($"conn:disconnect:{row.ConnectorId}:{row.ConnectionId}")
                    .Small()
                    .Sends(new SettingsDisconnectConnection(row.ConnectorId, row.ConnectionId))
                    .ToNode(),
            ], maxVisible: 3, automationName: $"{row.DisplayName} actions"));
    }

    private static SettingsRowModel ToolServerRow(ConnectionRow row)
    {
        var (statusKind, statusLabel) = Status(row);
        return new SettingsRowModel(
            $"mcp:row:{row.ConnectionId}",
            row.DisplayName,
            row.Subtitle,
            Control: _ => OverflowSafeActionRow(
            [
                StatusPill(statusKind, statusLabel),
                DangerButton("Remove", Icons.Trash2)
                    .Key($"mcp:{row.ConnectionId}")
                    .Small()
                    .Sends(new SettingsMcpRemove(row.ConnectionId))
                    .ToNode(),
            ], maxVisible: 2, automationName: $"{row.DisplayName} actions"));
    }

    private static SettingsRowModel OfferRow(ConnectorOfferRow offer)
    {
        var method = offer.AuthMethods.FirstOrDefault(static candidate => string.Equals(candidate.Kind, "oauth", StringComparison.Ordinal));
        var ready = method?.Ready == true;
        return new SettingsRowModel(
            $"conn:offer:{offer.Id}",
            offer.DisplayName,
            method?.DisplayName ?? string.Join(", ", offer.AuthMethods.Select(static candidate => candidate.DisplayName)),
            Control: _ => HStack(Space.Sm)[
                StatusPill(ready ? StatusKind.Idle : StatusKind.NeedsYou, ready ? "Not connected" : method?.NotReadyReason ?? "Needs deployment setup"),
                PrimaryButton("Sign in", "plug")
                    .Key($"conn:oauth:{offer.Id}")
                    .Small()
                    .Disabled(!ready)
                    .WithIntent(IntentKind.OpenWindow, $"/connections/login/{offer.Id}")
            ]);
    }

    private static (StatusKind Kind, string Label) Status(ConnectionRow row) => row.Status switch
    {
        ConnectionStatus.Connected when row.ToolCount > 0 => (StatusKind.Done, $"Connected · {row.ToolCount} tools"),
        ConnectionStatus.Connected => (StatusKind.Done, "Connected"),
        ConnectionStatus.Expired => (StatusKind.NeedsYou, "Expired"),
        ConnectionStatus.Failing => (StatusKind.Error, string.IsNullOrWhiteSpace(row.Detail) ? "Failing" : $"Failing · {row.Detail}"),
        _ => (StatusKind.Idle, "Disconnected"),
    };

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
                SoftButton("Manage", "monitor")
                    .Key($"conn:device-manage:{device.MachineId}")
                    .Small()
                    .Sends(new SettingsNavigate("general", "devices"))
                    .ToNode()
            ])).ToList();

        rows.Add(new SettingsRowModel("conn:devices", devices.Length > 0 ? "Manage paired PCs" : "No paired PCs in view",
            devices.Length > 0
                ? "Link a new PC or revoke one on Devices."
                : "Open Devices to link this PC or see the cloud brain's enrolled PCs.",
            Control: _ => SoftButton("Devices", "monitor")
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
                            SoftButton("Open github.com/login/device ↗", "external-link")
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
        var locked = managed || !state.WebhooksTunnelOwner;
        var lockedReason = managed
            ? "Managed by deployment policy."
            : !state.WebhooksTunnelOwner
                ? "Only this PC's owner can toggle the public webhook tunnel."
                : null;
        var shown = managed ? $"{label} (managed)" : state.WebhooksTunnelOwner ? label : $"{label} (this PC's owner only)";
        return VStack(Space.Xs)[
            context.Children.ToggleSwitch(SettingsControls.WebhooksTunnel,
                new ToggleSwitchProps(
                    shown,
                    IsEnabled: !locked,
                    AutomationName: label,
                    IsOn: isOn,
                    OnChange: Sends(new SettingsSetToggle(SettingsControls.WebhooksTunnel, isOn)),
                    Locked: locked,
                    LockedReason: lockedReason)),
            MutedText("Opens a cloudflared tunnel to this PC's webhook listener only. Off: connections catch up after each start.")
        ];
    }
}
