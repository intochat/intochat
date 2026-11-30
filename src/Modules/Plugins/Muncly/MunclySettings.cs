using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using DigitalBrain.Log;
using IntoChat.OS.Host.Logging;
using Microsoft.Extensions.Logging;

namespace IntoChat.Muncly;

// What Settings > Apps > Muncly CRM remembers beyond the MCP connection itself: the tool selection to restore when the person
// lets Ino use the app again after turning it off.
internal sealed class MunclySettingsRecord
{
    public bool InoOff { get; set; }
    public string[]? RememberedAllowedTools { get; set; }
}

// Muncly CRM's page under Settings > Apps: the connection (URL, status, re-probe, disconnect, a link to the account in
// Settings > Connections), every MCP tool with its own switch, and Ino's access. Each change lands on the brain's
// connection/mcp/muncly-crm neuron, which enforces it: a tool that is off is not offered to Ino and cannot run, and
// "Ask before changes" makes every non-read-only tool call wait for the person's approval.
[Neuron(TypeName)]
internal sealed partial class MunclySettings : Neuron<MunclySettingsRecord>, IAppSettings
{
    public const string TypeName = IAppSettings.TypePrefix + "muncly";

    private static readonly ILogger ConsoleLog = OsConsoleLog.For<MunclySettings>();

    public const string ProbeRow = "probe";
    public const string DisconnectRow = "disconnect";
    public const string InoUseRow = "ino-use";
    public const string AskChangesRow = "ask-changes";
    public const string AllToolsRow = "tools-all";
    public const string ToolRowPrefix = "tool:";
    public const string ConnectionsLink = "os://window/settings?section=connections";

    [Slot(Required = false)] private partial SlotCollection<IMcpToolConnection> McpServers { get; }
    [Slot(Required = false)] private partial SlotCollection<IConnection> Connections { get; }

    private NeuronId ConnectionId => IMcpToolConnection.NeuronIdOf(Id.Brain, MunclyOptions.DefaultMcpServerName);

    public async Task<AppSettingsPage> Read(CancellationToken ct = default)
        => Page(await ReadServer(ct), State, notice: null);

    public async Task<AppSettingsPage> Apply(AppSettingChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        RequirePerson();
        var server = await ReadServer(ct);
        string? notice = null;
        var row = change.RowId ?? "";

        switch (row)
        {
            case ProbeRow:
                var probed = await Connections[ConnectionId].Probe();
                server = await ReadServer(ct);
                notice = $"Probed: {probed.Status}.";
                break;

            case DisconnectRow:
                await Connections[ConnectionId].Disconnect();
                await McpServers[ConnectionId].DisconnectServer(ct);
                server = await ReadServer(ct);
                notice = "Muncly CRM is disconnected. Connect it again from the Muncly CRM app.";
                break;

            case InoUseRow when change.On is { } on && server is not null:
                if (on == !State.InoOff) { break; }
                if (on)
                {
                    server = await Configure(server, State.RememberedAllowedTools, server.ConfirmationMode, ct);
                    await Store(new MunclySettingsRecord { InoOff = false, RememberedAllowedTools = null });
                }
                else
                {
                    var remembered = server.AllowedTools?.ToArray();
                    server = await Configure(server, [], server.ConfirmationMode, ct);
                    await Store(new MunclySettingsRecord { InoOff = true, RememberedAllowedTools = remembered });
                }
                break;

            case AskChangesRow when change.On is { } ask && server is not null:
                server = await Configure(server, server.AllowedTools, ask ? McpConfirmationMode.Changes : McpConfirmationMode.None, ct);
                break;

            case AllToolsRow when server is not null:
                if (State.InoOff) { await Store(new MunclySettingsRecord { InoOff = true, RememberedAllowedTools = null }); }
                else { server = await Configure(server, null, server.ConfirmationMode, ct); }
                break;

            default:
                if (row.StartsWith(ToolRowPrefix, StringComparison.Ordinal) && change.On is { } toolOn && server is not null)
                {
                    var tool = row[ToolRowPrefix.Length..];
                    var all = server.Tools.Select(static t => t.Name).ToArray();
                    if (!all.Contains(tool, StringComparer.Ordinal)) { break; }
                    var current = State.InoOff ? State.RememberedAllowedTools : server.AllowedTools;
                    var next = ToggleTool(all, current, tool, toolOn);
                    if (State.InoOff) { await Store(new MunclySettingsRecord { InoOff = true, RememberedAllowedTools = next }); }
                    else { server = await Configure(server, next, server.ConfirmationMode, ct); }
                }
                break;
        }

        return Page(server, State, notice);
    }

    // The allow list after one tool's switch: null when every tool is on, so a tool the server adds later is on by default.
    internal static string[]? ToggleTool(string[] all, string[]? allowed, string tool, bool on)
    {
        var set = new HashSet<string>(allowed ?? all, StringComparer.Ordinal);
        if (on) { set.Add(tool); } else { set.Remove(tool); }
        return all.All(set.Contains) ? null : [.. all.Where(set.Contains)];
    }

    internal static AppSettingsPage Page(McpServerState? server, MunclySettingsRecord state, string? notice)
    {
        if (server is null || string.IsNullOrWhiteSpace(server.Url))
        {
            return new AppSettingsPage(
                [
                    new AppSettingsSection("connection", "Connection",
                    [
                        new AppSettingRow("status", "Status", Value: "Not connected"),
                        new AppSettingRow("account", "Account", AppSettingRowKind.Link, Value: "Sign in from Settings > Connections", Link: ConnectionsLink),
                    ], Description: "Open the Muncly CRM app to connect your workspace."),
                ],
                Status: "Not connected",
                StatusTone: "neutral",
                Notice: notice);
        }

        var origin = Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : server.Url;
        var (status, tone) = server.Connected
            ? ("Connected", "ok")
            : !string.IsNullOrWhiteSpace(server.Error) ? ("Unreachable", "error") : ("Disconnected", "neutral");
        var probed = server.RefreshedAt is { } at ? $" · probed {at:yyyy-MM-dd HH:mm} UTC" : "";
        var effective = state.InoOff ? state.RememberedAllowedTools : server.AllowedTools;
        var enabled = server.Tools.Count(t => McpClientSession.IsToolAllowed(t.Name, effective));

        AppSettingRow[] connection =
        [
            new("url", "URL", Value: origin),
            new("endpoint", "MCP endpoint", Value: server.Url),
            new("status", "Status", Value: status + probed + (server.Connected || string.IsNullOrWhiteSpace(server.Error) ? "" : $" · {server.Error}")),
            new("account", "Account", AppSettingRowKind.Link, Value: "Manage sign-in in Connections", Link: ConnectionsLink),
            new(ProbeRow, "Re-probe", AppSettingRowKind.Action),
            new(DisconnectRow, "Disconnect", AppSettingRowKind.Danger),
        ];

        AppSettingRow[] tools =
        [
            new(AllToolsRow, "Turn every tool on", AppSettingRowKind.Action, Enabled: enabled < server.Tools.Length),
            .. server.Tools
                .OrderBy(static t => t.Name, StringComparer.Ordinal)
                .Select(t => new AppSettingRow(
                    ToolRowPrefix + t.Name,
                    ToolLabel(t),
                    AppSettingRowKind.Toggle,
                    Value: t.ReadOnly ? "reads" : "changes",
                    Detail: ToolDetail(t),
                    On: McpClientSession.IsToolAllowed(t.Name, effective))),
        ];

        AppSettingRow[] ino =
        [
            new(InoUseRow, "Ino can use this app", AppSettingRowKind.Toggle, Detail: "Off: Ino is offered none of these tools.", On: !state.InoOff),
            new(AskChangesRow, "Ask before changes", AppSettingRowKind.Toggle,
                Detail: "Ino asks you before every tool call that creates, updates or deletes; reading runs freely.",
                On: server.ConfirmationMode is McpConfirmationMode.Changes or McpConfirmationMode.EveryCall,
                Enabled: !state.InoOff),
        ];

        return new AppSettingsPage(
            [
                new AppSettingsSection("tools", $"MCP tools · {enabled} of {server.Tools.Length} on", tools, Searchable: true,
                    Description: server.Tools.Length == 0 ? "No tools discovered yet. Re-probe once the CRM answers." : null),
                new AppSettingsSection("connection", "Connection", connection),
                new AppSettingsSection("ino", "Ino access", ino),
            ],
            Status: server.Connected ? $"Connected · {server.Tools.Length} tools" : status,
            StatusTone: tone,
            Notice: notice);
    }

    // "list_records" reads as "List records"; a server's own title wins when it has one.
    internal static string ToolLabel(ToolDescriptor tool)
    {
        var title = tool.Title?.Trim();
        if (!string.IsNullOrEmpty(title) && !string.Equals(title, tool.Name, StringComparison.Ordinal)) { return title; }
        var words = tool.Name.Replace('_', ' ').Replace('-', ' ').Trim();
        return words.Length == 0 ? tool.Name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static string ToolDetail(ToolDescriptor tool)
    {
        var description = string.IsNullOrWhiteSpace(tool.Description) ? tool.Title : tool.Description.Trim();
        return string.IsNullOrWhiteSpace(tool.InputSchema) ? description : $"{description}\n\nInput schema: {tool.InputSchema}";
    }

    private async Task<McpServerState?> ReadServer(CancellationToken ct)
    {
        try { return await McpServers[ConnectionId].ReadState(ct); }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            ConsoleLog.LogSwallowed(error, "Reading the Muncly CRM connection for its settings page.");
            return null;
        }
    }

    private Task<McpServerState> Configure(McpServerState server, string[]? allowed, McpConfirmationMode mode, CancellationToken ct)
        => McpServers[ConnectionId].Configure(
            new McpConnectionConfig(server.Url, server.Title, server.HeaderName, server.HeaderPrefix, allowed, mode),
            ct);

    // An app's page changes what Ino may do, so only the person changes it: never Ino, never another app.
    private void RequirePerson()
    {
        if (Context?.Caller is not { Actor: Actor.Person } caller || !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only a person of this brain changes Muncly CRM's settings.");
        }
    }
}
