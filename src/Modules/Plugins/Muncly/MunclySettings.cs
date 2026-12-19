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

internal sealed class MunclySettingsRecord
{
    public bool InoOff { get; set; }
    public string[]? RememberedAllowedTools { get; set; }
}

[Neuron(TypeName)]
internal sealed partial class MunclySettings(ILogger<MunclySettings>? logger = null) : Neuron<MunclySettingsRecord>, IAppSettings
{
    public const string TypeName = IAppSettings.TypePrefix + "muncly";
    public const string ProbeRow = "probe";
    public const string DisconnectRow = "disconnect";
    public const string InoUseRow = McpAppSettings.InoUseRow;
    public const string AskChangesRow = McpAppSettings.AskChangesRow;
    public const string AllToolsRow = McpAppSettings.AllToolsRow;
    public const string ToolRowPrefix = McpAppSettings.ToolRowPrefix;
    public const string ConnectionsLink = "os://window/settings?section=connections";

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<MunclySettings>.Instance;

    private NeuronId ConnectionId => IMcpToolConnection.NeuronIdOf(Id.Brain, MunclyOptions.DefaultMcpServerName);

    public async Task<AppSettingsPage> Read(CancellationToken ct = default)
        => Page(await ReadServer(ct), State, notice: null);

    public async Task<AppSettingsPage> Apply(AppSettingChange change, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        RequirePerson();
        var server = await ReadServer(ct);
        var (nextServer, notice) = await ApplyChangeAsync(change, server, ct).ConfigureAwait(true);
        return Page(nextServer, State, notice);
    }

    internal static AppSettingsPage Page(McpServerState? server, MunclySettingsRecord state, string? notice)
    {
        if (server is null || string.IsNullOrWhiteSpace(server.Url))
        {
            return EmptyPage(notice);
        }
        var origin = Uri.TryCreate(server.Url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : server.Url;
        var (status, tone) = server.Connected ? ("Connected", "ok")
            : !string.IsNullOrWhiteSpace(server.Error) ? ("Unreachable", "error") : ("Disconnected", "neutral");
        var probed = server.RefreshedAt is { } at ? $" \u00b7 probed {at:yyyy-MM-dd HH:mm} UTC" : "";
        var access = new McpAppSettings.Access(state.InoOff, state.RememberedAllowedTools);
        AppSettingRow[] connection =
        [
            new("url", "URL", Value: origin),
            new("endpoint", "MCP endpoint", Value: server.Url),
            new("status", "Status", Value: status + probed + (server.Connected || string.IsNullOrWhiteSpace(server.Error) ? "" : $" \u00b7 {server.Error}")),
            new("account", "Account", AppSettingRowKind.Link, Value: "Manage sign-in in Connections", Link: ConnectionsLink),
            new(ProbeRow, "Re-probe", AppSettingRowKind.Action),
            new(DisconnectRow, "Disconnect", AppSettingRowKind.Danger),
        ];
        return new AppSettingsPage(
            [McpAppSettings.ToolsSection(server, access, "No tools discovered yet. Re-probe once the CRM answers."), new("connection", "Connection", connection), McpAppSettings.InoSection(server, access)],
            Status: server.Connected ? $"Connected \u00b7 {server.Tools.Length} tools" : status, StatusTone: tone, Notice: notice);
    }

    private async Task<(McpServerState? Server, string? Notice)> ApplyChangeAsync(AppSettingChange change, McpServerState? server, CancellationToken ct)
    {
        var row = change.RowId ?? "";
        if (row == ProbeRow)
        {
            var probed = await Brain.Get<IConnection>(ConnectionId).Probe();
            return (await ReadServer(ct), $"Probed: {probed.Status}.");
        }
        if (row == DisconnectRow)
        {
            await Brain.Get<IConnection>(ConnectionId).Disconnect();
            await Brain.Get<IMcpToolConnection>(ConnectionId).DisconnectServer(ct);
            return (await ReadServer(ct), "Muncly CRM is disconnected. Connect it again from the Muncly CRM app.");
        }
        return (await ApplyMcpSettingAsync(change, server, ct).ConfigureAwait(true), null);
    }

    private async Task<McpServerState?> ApplyMcpSettingAsync(AppSettingChange change, McpServerState? server, CancellationToken ct)
    {
        if (server is null) { return null; }
        var access = new McpAppSettings.Access(State.InoOff, State.RememberedAllowedTools);
        if (await McpAppSettings.ApplyAsync(change, server, access, (allowed, mode) => Configure(server, allowed, mode, ct)) is not { } applied)
        {
            return server;
        }
        if (applied.Access != access)
        {
            await Store(new MunclySettingsRecord { InoOff = applied.Access.InoOff, RememberedAllowedTools = applied.Access.RememberedAllowedTools });
        }
        return applied.Server;
    }

    private static AppSettingsPage EmptyPage(string? notice) => new(
        [
            new AppSettingsSection("connection", "Connection",
            [
                new AppSettingRow("status", "Status", Value: "Not connected"),
                new AppSettingRow("account", "Account", AppSettingRowKind.Link, Value: "Sign in from Settings > Connections", Link: ConnectionsLink),
            ], Description: "Open the Muncly CRM app to connect your workspace."),
        ],
        Status: "Not connected", StatusTone: "neutral", Notice: notice);

    private async Task<McpServerState?> ReadServer(CancellationToken ct)
    {
        try { return await Brain.Get<IMcpToolConnection>(ConnectionId).ReadState(ct); }
        catch (Exception error) when (error is not OperationCanceledException and not UnauthorizedAccessException)
        {
            WarnReadingConnection(_logger, error);
            return null;
        }
    }

    private Task<McpServerState> Configure(McpServerState server, string[]? allowed, McpConfirmationMode mode, CancellationToken ct)
        => Brain.Get<IMcpToolConnection>(ConnectionId).Configure(
            new McpConnectionConfig(server.Url, server.Title, server.HeaderName, server.HeaderPrefix, allowed, mode), ct);

    private void RequirePerson()
    {
        if (Context?.Caller is not { Actor: Actor.Person } caller || !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Only a person of this brain changes Muncly CRM's settings.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading the Muncly CRM connection for its settings page failed.")]
    private static partial void WarnReadingConnection(ILogger logger, Exception exception);
}
