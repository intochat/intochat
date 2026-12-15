using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
internal sealed partial class MunclySettings(ILogger<MunclySettings>? logger = null) : Neuron<MunclySettingsRecord>, IAppSettings
{
    public const string TypeName = IAppSettings.TypePrefix + "muncly";

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<MunclySettings>.Instance;

    public const string ProbeRow = "probe";
    public const string DisconnectRow = "disconnect";
    public const string InoUseRow = McpAppSettings.InoUseRow;
    public const string AskChangesRow = McpAppSettings.AskChangesRow;
    public const string AllToolsRow = McpAppSettings.AllToolsRow;
    public const string ToolRowPrefix = McpAppSettings.ToolRowPrefix;
    public const string ConnectionsLink = "os://window/settings?section=connections";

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
                var probed = await Brain.Get<IConnection>(ConnectionId).Probe();
                server = await ReadServer(ct);
                notice = $"Probed: {probed.Status}.";
                break;

            case DisconnectRow:
                await Brain.Get<IConnection>(ConnectionId).Disconnect();
                await Brain.Get<IMcpToolConnection>(ConnectionId).DisconnectServer(ct);
                server = await ReadServer(ct);
                notice = "Muncly CRM is disconnected. Connect it again from the Muncly CRM app.";
                break;

            default:
                if (server is not null
                    && await McpAppSettings.ApplyAsync(change, server, new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools),
                        (allowed, mode) => Configure(server, allowed, mode, ct)) is { } applied)
                {
                    server = applied.Server;
                    if (applied.Access != new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools))
                    {
                        await Store(new MunclySettingsRecord { InoOff = applied.Access.InoOff, RememberedAllowedTools = applied.Access.RememberedAllowedTools });
                    }
                }
                break;
        }

        return Page(server, State, notice);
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
        var access = new McpAppSettings.Access(state.InoOff, state.RememberedAllowedTools);

        AppSettingRow[] connection =
        [
            new("url", "URL", Value: origin),
            new("endpoint", "MCP endpoint", Value: server.Url),
            new("status", "Status", Value: status + probed + (server.Connected || string.IsNullOrWhiteSpace(server.Error) ? "" : $" · {server.Error}")),
            new("account", "Account", AppSettingRowKind.Link, Value: "Manage sign-in in Connections", Link: ConnectionsLink),
            new(ProbeRow, "Re-probe", AppSettingRowKind.Action),
            new(DisconnectRow, "Disconnect", AppSettingRowKind.Danger),
        ];

        return new AppSettingsPage(
            [
                McpAppSettings.ToolsSection(server, access, "No tools discovered yet. Re-probe once the CRM answers."),
                new AppSettingsSection("connection", "Connection", connection),
                McpAppSettings.InoSection(server, access),
            ],
            Status: server.Connected ? $"Connected · {server.Tools.Length} tools" : status,
            StatusTone: tone,
            Notice: notice);
    }

    private async Task<McpServerState?> ReadServer(CancellationToken ct)
    {
        try { return await Brain.Get<IMcpToolConnection>(ConnectionId).ReadState(ct); }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Warn_Reading_the_Muncly_CRM_connection_fo(_logger, error);
            return null;
        }
    }

    private Task<McpServerState> Configure(McpServerState server, string[]? allowed, McpConfirmationMode mode, CancellationToken ct)
        => Brain.Get<IMcpToolConnection>(ConnectionId).Configure(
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Muncly CRM connection for its settings page.")]
    private static partial void Warn_Reading_the_Muncly_CRM_connection_fo(ILogger logger, Exception exception);
}
