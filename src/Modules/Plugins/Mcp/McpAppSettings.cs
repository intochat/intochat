using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Mcp;

internal static class McpAppSettings
{
    public const string InoUseRow = "ino-use";
    public const string AskChangesRow = "ask-changes";
    public const string AllToolsRow = "tools-all";
    public const string ToolRowPrefix = "tool:";

    internal sealed record Access(bool InoOff, string[]? RememberedAllowedTools);

    public static async Task<(McpServerState Server, Access Access)?> ApplyAsync(
        AppSettingChange change,
        McpServerState server,
        Access access,
        Func<string[]?, McpConfirmationMode, Task<McpServerState>> configure)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(configure);
        var row = change.RowId ?? "";
        return row switch
        {
            InoUseRow when change.On is { } on => await ApplyInoUseAsync(on, server, access, configure).ConfigureAwait(true),
            AskChangesRow when change.On is { } ask => (await configure(server.AllowedTools, ask ? McpConfirmationMode.Changes : McpConfirmationMode.None).ConfigureAwait(true), access),
            AllToolsRow => access.InoOff ? (server, new Access(true, null)) : (await configure(null, server.ConfirmationMode).ConfigureAwait(true), access),
            _ => await ApplyToolToggleAsync(row, change.On, server, access, configure).ConfigureAwait(true),
        };
    }

    public static AppSettingsSection ToolsSection(McpServerState server, Access access, string emptyDescription)
    {
        ArgumentNullException.ThrowIfNull(server);
        var effective = access.InoOff ? access.RememberedAllowedTools : server.AllowedTools;
        var enabled = EnabledCount(server, access);
        AppSettingRow[] rows =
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
        return new AppSettingsSection("tools", $"MCP tools \u00b7 {enabled} of {server.Tools.Length} on", rows, Searchable: true,
            Description: server.Tools.Length == 0 ? emptyDescription : null);
    }

    public static AppSettingsSection InoSection(McpServerState server, Access access) => new("ino", "Ino access",
    [
        new(InoUseRow, "Ino can use this app", AppSettingRowKind.Toggle, Detail: "Off: Ino is offered none of these tools.", On: !access.InoOff),
        new(AskChangesRow, "Ask before changes", AppSettingRowKind.Toggle,
            Detail: "Ino asks you before every tool call that creates, updates or deletes; reading runs freely.",
            On: server.ConfirmationMode is McpConfirmationMode.Changes or McpConfirmationMode.EveryCall,
            Enabled: !access.InoOff),
    ]);

    public static int EnabledCount(McpServerState server, Access access)
        => server.Tools.Count(t => McpClientSession.IsToolAllowed(t.Name, access.InoOff ? access.RememberedAllowedTools : server.AllowedTools));

    internal static string[]? ToggleTool(string[] all, string[]? allowed, string tool, bool on)
    {
        var set = new HashSet<string>(allowed ?? all, StringComparer.Ordinal);
        if (on) { set.Add(tool); } else { set.Remove(tool); }
        return all.All(set.Contains) ? null : [.. all.Where(set.Contains)];
    }

    internal static string ToolLabel(ToolDescriptor tool)
    {
        var title = tool.Title?.Trim();
        if (!string.IsNullOrEmpty(title) && !string.Equals(title, tool.Name, StringComparison.Ordinal)) { return title; }
        var words = tool.Name.Replace('_', ' ').Replace('-', ' ').Trim();
        return words.Length == 0 ? tool.Name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static async Task<(McpServerState, Access)> ApplyInoUseAsync(
        bool on, McpServerState server, Access access, Func<string[]?, McpConfirmationMode, Task<McpServerState>> configure)
    {
        if (on == !access.InoOff) { return (server, access); }
        return on
            ? (await configure(access.RememberedAllowedTools, server.ConfirmationMode).ConfigureAwait(true), new Access(false, null))
            : (await configure([], server.ConfirmationMode).ConfigureAwait(true), new Access(true, server.AllowedTools?.ToArray()));
    }

    private static async Task<(McpServerState, Access)?> ApplyToolToggleAsync(
        string row, bool? on, McpServerState server, Access access, Func<string[]?, McpConfirmationMode, Task<McpServerState>> configure)
    {
        if (!row.StartsWith(ToolRowPrefix, StringComparison.Ordinal) || on is not { } toolOn) { return null; }
        var tool = row[ToolRowPrefix.Length..];
        var all = server.Tools.Select(static t => t.Name).ToArray();
        if (!all.Contains(tool, StringComparer.Ordinal)) { return (server, access); }
        var next = ToggleTool(all, access.InoOff ? access.RememberedAllowedTools : server.AllowedTools, tool, toolOn);
        return access.InoOff
            ? (server, new Access(true, next))
            : (await configure(next, server.ConfirmationMode).ConfigureAwait(true), access);
    }

    private static string ToolDetail(ToolDescriptor tool)
    {
        var description = string.IsNullOrWhiteSpace(tool.Description) ? tool.Title : tool.Description.Trim();
        return string.IsNullOrWhiteSpace(tool.InputSchema) ? description : $"{description}\n\nInput schema: {tool.InputSchema}";
    }
}
