using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.Tools.Approvals;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

internal static class NotificationsKeyboardPages
{
    internal static SettingsPageModel NotificationsPage(SettingsContext context)
    {
        var state = context.App.Workspace;
        var pending = state.PendingApprovals ?? [];
        var groups = new List<SettingsGroupModel>
        {
            new("preferences", "Notify me about", [
                new("notify:approvals", "Pending approvals", "Approvals and confirmations that are waiting for you.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-approvals", "Notify me about approvals", state.NotifyApprovals)),
                new("notify:jobs", "Background jobs", "Jobs and long-running agent work that finish while you are elsewhere.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-jobs", "Notify me about background jobs", state.NotifyBackgroundJobs)),
                new("notify:connections", "Connection health", "Expired sign-ins and connections that stop working.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "notify-connections", "Notify me about connection health", state.NotifyConnectionHealth)),
                new("notify:quiet", "Quiet hours", "No sounds or emails between 22:00 and 07:00. Approvals still wait under the bell.",
                    Control: ctx => SettingsControls.InlineToggle(ctx.Children, state.Variables, "quiet-hours", "Quiet hours", state.QuietHoursEnabled)),
            ]),
        };
        if (pending.Count > 0)
        {
            groups.Add(new SettingsGroupModel("approvals", "Waiting for you",
                [.. pending.Select(static a => new SettingsRowModel($"settings-approval-{a.PlanId}", a.Title, Custom: new(_ => ApprovalCard(a))))]));
        }

        var summary = new SettingsCustomField(_ => Grid(
            2,
            Space.Sm,
            new MetricTileNode("notify-pending-kpi", "settings", "Pending Approvals", $"{pending.Count}", Delta: "Person-only gates", DeltaTone: pending.Count > 0 ? "accent" : "done", StatusLabel: pending.Count > 0 ? "Needs you" : "Clear", StatusTone: pending.Count > 0 ? "accent" : "done"),
            new MetricTileNode("notify-quiet-kpi", "settings", "Quiet Hours", state.QuietHoursEnabled ? "22:00 – 07:00" : "Off", Delta: "Approvals still wait under bell", DeltaTone: "neutral", StatusLabel: state.QuietHoursEnabled ? "Active" : "Standard", StatusTone: state.QuietHoursEnabled ? "done" : "neutral")));
        return new SettingsPageModel("notifications", "Notifications", "What IntoChat tells you about, and when.", groups, Leading: [summary]);
    }

    private static Node ApprovalCard(Approval approval)
    {
        var visual = VisualCatalog.ForApproval(approval.Subject);
        return new ApprovalCardNode($"settings-approval-{approval.PlanId}", approval.PlanId, approval.Title, approval.Detail,
            [new ApprovalRowNode("Subject", "", approval.Subject)], SystemName: "Ino", Status: "pending", Icon: visual.IconKey, CapabilityLabel: visual.Label);
    }

    internal static SettingsPageModel KeyboardPage() => new(
        "keyboard", "Keyboard", "Global Console, Companion Mascot, and in-app shortcuts.",
        [
            new SettingsGroupModel("shortcuts", "Keyboard shortcuts", [
                new("keyboard:global-console", "Global IntoChat Console", "Anywhere on screen · Summon the floating console and Companion Mascot.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+/"), new KeyCap("⌘/"))),
                new("keyboard:in-app-console", "In-App Console", "IntoChat · Open the command bar inside the active window.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+K"), new KeyCap("⌘K"))),
                new("keyboard:new-chat", "New Chat Session", "IntoChat · Start a fresh conversation.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+N"), new KeyCap("⌘N"))),
                new("keyboard:new-window", "New Window", "IntoChat · Open a new desktop window.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+Shift+N"), new KeyCap("⌘⇧N"))),
                new("keyboard:settings", "Settings", "IntoChat · Open preferences.", Control: _ => HStack(Space.Xs, new KeyCap("Ctrl+,"), new KeyCap("⌘,"))),
                new("keyboard:dismiss", "Dismiss overlay or clear search", "IntoChat · Close open popovers, sheets, or active search.", Control: _ => new KeyCap("Esc")),
                new("keyboard:table", "Shortcut reference", Custom: new(_ => new DataTable("Shortcut reference", ["Scope", "Action", "Shortcut"], [
                    ["Anywhere", "Global IntoChat Console", "Ctrl+/ · ⌘/"],
                    ["IntoChat", "In-App Console", "Ctrl+K / ⌘K"],
                    ["IntoChat", "New Chat Session", "Ctrl+N / ⌘N"],
                    ["IntoChat", "New Window", "Ctrl+Shift+N / ⌘⇧N"],
                    ["IntoChat", "Settings", "Ctrl+, / ⌘,"],
                    ["IntoChat", "Dismiss overlay or clear search", "Esc"],
                ]))),
            ]),
        ]);
}
