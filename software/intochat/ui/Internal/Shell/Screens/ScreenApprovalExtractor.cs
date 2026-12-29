using IntoChat.Sdk.Tools.Approvals;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Sdk.UI;
using IntoChat.Software.UI.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.UI.Internal.Shell.Screens;

internal static partial class ScreenApprovalExtractor
{
    public static ScreenNodeItem[] ExtractNodes(JsonElement? root)
    {
        if (root is null || root.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) { return []; }
        var results = new List<ScreenNodeItem>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<JsonElement>([root.Value]);

        while (pending.Count > 0)
        {
            var element = pending.Pop();
            if (element.ValueKind == JsonValueKind.Object)
            {
                TryCollectInteractiveNode(element, seenKeys, results);
                foreach (var prop in element.EnumerateObject().Where(p => p.Name is not ("command" or "args" or "intent" or "resolve" or "onClose" or "onDismiss" or "onSubmit" or "onToggle" or "onSelect" or "onChange" or "onSave" or "onSearch" or "onPlay" or "onRename" or "onClearAll" or "select")))
                {
                    pending.Push(prop.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) { pending.Push(item); }
            }
        }
        return [.. results];
    }

    public static async Task<ScreenApprovalItem[]> ExtractApprovalsAsync(
        Func<string, IApprovals> resolveApprovals, Func<string, IConfirmations> resolveInbox,
        ILogger? log, string brain, string appId, JsonElement? root)
    {
        var items = new List<ScreenApprovalItem>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        await AppendApprovalsFromNeuronsAsync(resolveApprovals, resolveInbox, log, brain, appId, seenIds, items);
        if (root is { ValueKind: JsonValueKind.Object }) { AppendResolveNodes(root.Value, appId, seenIds, items); }
        return [.. items];
    }

    public static string FormatTitle(string appId)
        => string.IsNullOrWhiteSpace(appId) ? "" : char.ToUpperInvariant(appId[0]) + appId[1..];

    private static void TryCollectInteractiveNode(JsonElement element, HashSet<string> seenKeys, List<ScreenNodeItem> results)
    {
        var key = ReadString(element, "key") ?? ReadString(element, "name");
        if (key is null) { return; }
        var kind = ReadString(element, "kind") ?? "action";
        if ((kind is "masterDetail" or "navigationView")
            && ReadString(element, "searchKey") is { Length: > 0 } searchKey
            && element.TryGetProperty("onSearch", out _)
            && seenKeys.Add(searchKey))
        {
            results.Add(new ScreenNodeItem(
                searchKey,
                "textBox",
                ReadString(element, "searchPlaceholder") ?? "Search",
                ReadString(element, "searchValue")));
        }

        if (kind == "navigationView"
            && element.TryGetProperty("items", out var navItems) && navItems.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in navItems.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object
                    && ReadString(item, "id") is { Length: > 0 } itemId
                    && item.TryGetProperty("onSelect", out _))
                {
                    var itemKey = $"nav:{itemId}";
                    if (seenKeys.Add(itemKey))
                    {
                        results.Add(new ScreenNodeItem(itemKey, "navItem", ReadString(item, "label") ?? itemId, ReadBoolOrNumber(item, "selected")));
                    }
                }
            }
        }

        var isInteractive = kind is "button" or "iconButton" or "textBox" or "toggle" or "checkBox" or "select" or "slider" or "tabs" or "approvalCard" or "dataTable" or "listItem" or "inlineSave" or "lottie" or "viewport"
                or "navigationView" or "modalOverlay" or "drawer" or "popover" or "expander" or "breadcrumbBar" or "hyperlinkPill" or "voiceClipCard" or "coloredTabStrip" or "callDock" or "filterChipBar" or "treeView"
            || element.TryGetProperty("intent", out _) || element.TryGetProperty("resolve", out _)
            || element.TryGetProperty("onClose", out _) || element.TryGetProperty("onDismiss", out _)
            || element.TryGetProperty("onSubmit", out _) || element.TryGetProperty("onToggle", out _)
            || element.TryGetProperty("onSelect", out _) || element.TryGetProperty("onChange", out _)
            || element.TryGetProperty("onSave", out _) || element.TryGetProperty("onSearch", out _)
            || element.TryGetProperty("onPlay", out _) || element.TryGetProperty("onRename", out _)
            || element.TryGetProperty("onClearAll", out _);
        if (!isInteractive || !seenKeys.Add(key)) { return; }

        var label = ReadString(element, "label") ?? ReadString(element, "title") ?? ReadString(element, "tooltip") ?? ReadString(element, "semanticsLabel") ?? ReadString(element, "studioId") ?? ReadString(element, "text") ?? key;
        var val = ReadString(element, "value")
            ?? ReadString(element, "selectedId")
            ?? ReadString(element, "source")
            ?? ReadString(element, "documentPath")
            ?? ReadBoolOrNumber(element, "isOn")
            ?? ReadBoolOrNumber(element, "value");
        results.Add(new ScreenNodeItem(key, kind, label, val));
    }

    private static string? ReadBoolOrNumber(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop)
            ? prop.ValueKind switch
            {
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => prop.GetRawText(),
                _ => null,
            }
            : null;

    private static async Task AppendApprovalsFromNeuronsAsync(
        Func<string, IApprovals> resolveApprovals, Func<string, IConfirmations> resolveInbox,
        ILogger? log, string brain, string appId, HashSet<string> seenIds, List<ScreenApprovalItem> items)
    {
        try
        {
            foreach (var a in await resolveApprovals(brain).Pending())
            {
                if ((appId == "confirmations" || string.Equals(a.Subject, appId, StringComparison.OrdinalIgnoreCase)
                    || a.Detail.Contains(appId, StringComparison.OrdinalIgnoreCase)) && seenIds.Add(a.PlanId))
                {
                    items.Add(new ScreenApprovalItem(a.PlanId, a.Title, a.Detail, appId, "pending"));
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (log is not null) { WarnApprovalsReadFailed(log, ex); }
            await AppendInboxFallbackAsync(resolveInbox, log, brain, appId, seenIds, items);
        }
    }

    private static async Task AppendInboxFallbackAsync(
        Func<string, IConfirmations> resolveInbox, ILogger? log, string brain, string appId,
        HashSet<string> seenIds, List<ScreenApprovalItem> items)
    {
        try
        {
            var pending = await resolveInbox(brain).Pending();
            foreach (var item in pending)
            {
                if (seenIds.Add(item.Request.Id)) { items.Add(new ScreenApprovalItem(item.Request.Id, item.Request.Title, item.Request.Body, appId, "pending")); }
            }
        }
        catch (Exception inboxEx) when (inboxEx is not OperationCanceledException)
        {
            if (log is not null) { WarnInboxReadFailed(log, inboxEx); }
        }
    }

    private static void AppendResolveNodes(JsonElement root, string appId, HashSet<string> seenIds, List<ScreenApprovalItem> items)
    {
        var pending = new Stack<JsonElement>([root]);
        while (pending.Count > 0)
        {
            var el = pending.Pop();
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("resolve", out var res) && res.ValueKind == JsonValueKind.Object
                    && ReadString(res, "planId") is { } planId && seenIds.Add(planId))
                {
                    items.Add(new ScreenApprovalItem(planId, ReadString(el, "title") ?? "Approval Request", ReadString(el, "subtitle") ?? "", appId, "pending"));
                }
                foreach (var prop in el.EnumerateObject().Where(p => p.Name is not ("command" or "args"))) { pending.Push(prop.Value); }
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray()) { pending.Push(item); }
            }
        }
    }

    private static string? ReadString(JsonElement el, string name)
        => el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "IApprovals could not be read for approval extraction.")]
    private static partial void WarnApprovalsReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "IConfirmationInbox could not be read for approval extraction.")]
    private static partial void WarnInboxReadFailed(ILogger logger, Exception exception);
}
