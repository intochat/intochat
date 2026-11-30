using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.Mcp;

// The rows an app with a remote MCP connection shows under Settings > Apps (Muncly CRM, Linear): every tool with its own switch,
// and Ino's access. Each change lands on the app's connection/mcp/{name} neuron, which enforces it: a tool that is off is not
// offered to Ino and cannot run, and "Ask before changes" makes every non-read-only call wait for the person's approval.
// What the page remembers beyond the connection (the tool selection to restore when Ino is let back in) is the app's Access.
internal static class McpAppSettings
{
    public const string InoUseRow = "ino-use";
    public const string AskChangesRow = "ask-changes";
    public const string AllToolsRow = "tools-all";
    public const string ToolRowPrefix = "tool:";

    internal sealed record Access(bool InoOff, string[]? RememberedAllowedTools);

    // The connection and access after one tool or Ino row changed, or null when the row is not one of these.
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
        switch (row)
        {
            case InoUseRow when change.On is { } on:
                if (on == !access.InoOff) { return (server, access); }
                return on
                    ? (await configure(access.RememberedAllowedTools, server.ConfirmationMode).ConfigureAwait(true), new Access(false, null))
                    : (await configure([], server.ConfirmationMode).ConfigureAwait(true), new Access(true, server.AllowedTools?.ToArray()));

            case AskChangesRow when change.On is { } ask:
                return (await configure(server.AllowedTools, ask ? McpConfirmationMode.Changes : McpConfirmationMode.None).ConfigureAwait(true), access);

            case AllToolsRow:
                return access.InoOff
                    ? (server, new Access(true, null))
                    : (await configure(null, server.ConfirmationMode).ConfigureAwait(true), access);

            default:
                if (!row.StartsWith(ToolRowPrefix, StringComparison.Ordinal) || change.On is not { } toolOn) { return null; }
                var tool = row[ToolRowPrefix.Length..];
                var all = server.Tools.Select(static t => t.Name).ToArray();
                if (!all.Contains(tool, StringComparer.Ordinal)) { return (server, access); }
                var next = ToggleTool(all, access.InoOff ? access.RememberedAllowedTools : server.AllowedTools, tool, toolOn);
                return access.InoOff
                    ? (server, new Access(true, next))
                    : (await configure(next, server.ConfirmationMode).ConfigureAwait(true), access);
        }
    }

    public static AppSettingsSection ToolsSection(McpServerState server, Access access, string emptyDescription)
    {
        ArgumentNullException.ThrowIfNull(server);
        var effective = access.InoOff ? access.RememberedAllowedTools : server.AllowedTools;
        var enabled = server.Tools.Count(t => McpClientSession.IsToolAllowed(t.Name, effective));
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
        return new AppSettingsSection("tools", $"MCP tools · {enabled} of {server.Tools.Length} on", rows, Searchable: true,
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

    // The allow list after one tool's switch: null when every tool is on, so a tool the server adds later is on by default.
    internal static string[]? ToggleTool(string[] all, string[]? allowed, string tool, bool on)
    {
        var set = new HashSet<string>(allowed ?? all, StringComparer.Ordinal);
        if (on) { set.Add(tool); } else { set.Remove(tool); }
        return all.All(set.Contains) ? null : [.. all.Where(set.Contains)];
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
}
