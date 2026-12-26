using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Connections;

internal sealed class ConnectionsSection : ISettingsSection
{
    public IReadOnlyList<string> Pages => ["connections"];

    public Node Render(string pageId, SettingsContext context)
        => SettingsPageRenderer.Render(ConnectionsPage(context), context);

    private static SettingsPageModel ConnectionsPage(SettingsContext context)
    {
        var state = context.App.Connections;
        var accounts = (state.Rows ?? []).Where(static r => r.Kind == ConnectionKind.Account).ToArray();
        var tools = (state.Rows ?? []).Where(static r => r.Kind == ConnectionKind.ToolServer).ToArray();
        var connectedCount = accounts.Count(static r => r.Status == ConnectionStatus.Connected);
        var offers = (state.Offers ?? [])
            .Where(static o => o.ExistingStatus != ConnectionStatus.Connected && o.AuthMethods.Any(static m => m.Kind == "oauth") && o.Id is not ("github" or "muncly" or "mcp"))
            .ToArray();

        var groups = new List<SettingsGroupModel>
        {
            new("accounts", "Accounts",
                accounts.Length > 0 ? [.. accounts.Select(AccountRow)] : [new SettingsRowModel("conn:none", "No accounts connected yet", "Connect a service below.")],
                Trailing: _ => StatusPill(connectedCount > 0 ? StatusKind.Done : StatusKind.Idle, $"{connectedCount} connected"),
                Description: "External accounts this brain holds, with their sealed credential"),
            new("tools", "Tool servers",
                tools.Length > 0 ? [.. tools.Select(ToolServerRow)] : [new SettingsRowModel("mcp:none", "No MCP servers configured yet.")],
                Description: "Streamable HTTP MCP servers whose tools reach Ino"),
            new("devices", "Devices", DeviceRows(context), Description: "Windows PCs enrolled in this brain; link or revoke them on Devices"),
        };

        if (offers.Length > 0)
        {
            groups.Add(new SettingsGroupModel("cloud", "Cloud accounts", [.. offers.Select(OfferRow)], Description: "Sign in to another service this deployment offers"));
        }

        groups.Add(GitHubGroup(state));
        groups.Add(new SettingsGroupModel("muncly", "Muncly CRM", [
            new SettingsRowModel("conn:muncly-form", "Muncly CRM workspace", "Connect your Muncly CRM workspace and MCP tools on connection/mcp/muncly-crm") { Below = ctx => SettingsControls.MunclyConnectForm(ctx.Children, state) },
        ]));
        groups.Add(new SettingsGroupModel("mcp-add", "Add Authenticated MCP Server", [
            new SettingsRowModel("conn:mcp-add-form", "Streamable HTTP MCP server", "Connect any Streamable HTTP MCP server with an optional Bearer token sealed in your vault") { Below = ctx => SettingsControls.McpAddFormControl(ctx.Children, state) },
        ]));

        var deviceCount = (context.App.Devices.EnrolledDevices ?? []).Length;
        var summary = new SettingsCustomField(_ => Grid(
            3,
            Space.Sm,
            new MetricTileNode("conn-accounts-kpi", "settings", "Connected Accounts", $"{connectedCount}", Delta: $"{accounts.Length} total", DeltaTone: connectedCount > 0 ? "done" : "neutral", StatusLabel: connectedCount > 0 ? "Active" : "None", StatusTone: connectedCount > 0 ? "done" : "neutral"),
            new MetricTileNode("conn-tools-kpi", "settings", "MCP Tool Servers", $"{tools.Length}", Delta: "Streamable HTTP", DeltaTone: tools.Length > 0 ? "done" : "neutral", StatusLabel: tools.Length > 0 ? "Mounted" : "None", StatusTone: tools.Length > 0 ? "done" : "neutral"),
            new MetricTileNode("conn-devices-kpi", "settings", "Enrolled PCs", $"{deviceCount}", Delta: "Local compute & files", DeltaTone: deviceCount > 0 ? "done" : "neutral", StatusLabel: deviceCount > 0 ? "Paired" : "None", StatusTone: deviceCount > 0 ? "done" : "neutral")));

        return new SettingsPageModel("connections", "Connections", "Accounts, tool servers and devices this brain holds.", groups,
            Leading: [summary])
        {
            Trailing = _ => Kit.Button("Refresh", new SettingsRefreshConnections(), ButtonVariant.Soft, Icons.RefreshCw, "conn:refresh", small: true),
        };
    }

    private static SettingsRowModel AccountRow(ConnectionRow row)
    {
        var (kind, label) = Status(row);
        return new SettingsRowModel($"conn:row:{row.Key}", row.DisplayName, row.Subtitle,
            Control: _ => new ActionRowNode([
                StatusPill(kind, label),
                Kit.Button("Probe", new SettingsProbeConnection(row.ConnectorId, row.ConnectionId), ButtonVariant.Soft, Icons.RefreshCw, $"conn:probe:{row.ConnectorId}:{row.ConnectionId}", small: true),
                Kit.Button("Disconnect", new SettingsDisconnectConnection(row.ConnectorId, row.ConnectionId), ButtonVariant.DangerSecondary, Icons.Trash2, $"conn:disconnect:{row.ConnectorId}:{row.ConnectionId}", small: true),
            ], MaxVisible: 3, AutomationName: $"{row.DisplayName} actions"));
    }

    private static SettingsRowModel ToolServerRow(ConnectionRow row)
    {
        var (kind, label) = Status(row);
        return new SettingsRowModel($"mcp:row:{row.ConnectionId}", row.DisplayName, row.Subtitle,
            Control: _ => new ActionRowNode([
                StatusPill(kind, label),
                Kit.Button("Probe", new SettingsProbeConnection("mcp", row.ConnectionId), ButtonVariant.Soft, Icons.RefreshCw, $"mcp:probe:{row.ConnectionId}", small: true),
                Kit.Button("Remove", new SettingsMcpRemove(row.ConnectionId), ButtonVariant.DangerSecondary, Icons.Trash2, $"mcp:{row.ConnectionId}", small: true),
            ], MaxVisible: 3, AutomationName: $"{row.DisplayName} actions"));
    }

    private static SettingsRowModel OfferRow(ConnectorOfferRow offer)
    {
        var method = offer.AuthMethods.FirstOrDefault(static c => c.Kind == "oauth");
        var ready = method?.Ready == true;
        return new SettingsRowModel($"conn:offer:{offer.Id}", offer.DisplayName,
            method?.DisplayName ?? string.Join(", ", offer.AuthMethods.Select(static c => c.DisplayName)),
            Control: _ => HStack(
                Space.Sm,
                StatusPill(ready ? StatusKind.Idle : StatusKind.NeedsYou, ready ? "Not connected" : method?.NotReadyReason ?? "Needs deployment setup"),
                Kit.Button("Sign in", new Intent(IntentKind.OpenWindow, $"/connections/login/{offer.Id}"), ButtonVariant.Primary, "plug", $"conn:oauth:{offer.Id}", small: true) with { Enabled = ready }));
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
            $"conn:device:{device.MachineId}", device.DeviceName,
            device.LastHeartbeatAt is { } hb ? $"Last seen · {hb.UtcDateTime:HH:mm:ss} UTC" : null,
            Control: _ => HStack(
                Space.Sm,
                StatusPill(device.Revoked ? StatusKind.Error : device.Online ? StatusKind.Done : StatusKind.Idle, device.Revoked ? "Revoked" : device.Online ? "Online" : "Offline"),
                Kit.Button("Manage", new SettingsNavigate("general", "devices"), ButtonVariant.Soft, "monitor", $"conn:device-manage:{device.MachineId}", small: true)))).ToList();
        rows.Add(new SettingsRowModel("conn:devices", devices.Length > 0 ? "Manage paired PCs" : "No paired PCs in view",
            devices.Length > 0 ? "Link a new PC or revoke one on Devices." : "Open Devices to link this PC or see the cloud brain's enrolled PCs.",
            Control: _ => Kit.Button("Devices", new SettingsNavigate("general", "devices"), ButtonVariant.Soft, "monitor", "conn:open-devices", small: true)));
        return rows;
    }

    private static SettingsGroupModel GitHubGroup(ConnectionsSettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("conn:github:device-flow", "GitHub Device Flow", "Sign in with GitHub; the brain registers its own webhook.",
                Control: _ => Kit.Button("Sign in with GitHub (Device Flow)", new SettingsStartDeviceFlow("github", "main"), ButtonVariant.Primary, "log-in", "settings:github:device-flow-start", small: true)) { Below = ctx => BuildDeviceFlowStatus(ctx.App.Connections) },
            new("conn:github:pat", "Fine-Grained PAT") { Below = ctx => SettingsControls.GitHubPatForm(ctx.Children, state) },
        };
        return new SettingsGroupModel("github", "GitHub", rows, Description: "Sign in with GitHub (Device Flow) or connect a repository via Fine-Grained PAT; the brain registers its own webhook");
    }

    private static Node? BuildDeviceFlowStatus(ConnectionsSettingsState conn)
    {
        if (string.IsNullOrWhiteSpace(conn.DeviceFlowUserCode))
        {
            return !string.IsNullOrWhiteSpace(conn.DeviceFlowStatus) ? new Text(conn.DeviceFlowStatus!) { Tone = "muted" } : null;
        }

        return VStack(
            Space.Xs,
            HStack(
                Space.Sm,
                StatusPill(StatusKind.NeedsYou, $"Code: {conn.DeviceFlowUserCode}"),
                Kit.Button("Open github.com/login/device ↗", new Intent(IntentKind.OpenWindow, conn.DeviceFlowVerificationUri ?? "https://github.com/login/device"), ButtonVariant.Soft, "external-link", "settings:github:device-flow-open", small: true),
                Kit.Button("Complete Sign-In", new SettingsCompleteDeviceFlow(conn.DeviceFlowId ?? ""), ButtonVariant.Primary, Icons.Check, "settings:github:device-flow-complete", small: true)),
            !string.IsNullOrWhiteSpace(conn.DeviceFlowStatus) ? new Text(conn.DeviceFlowStatus!) { Tone = "muted" } : null);
    }
}
