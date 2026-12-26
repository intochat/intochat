using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using System.Globalization;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

internal static class AppsMemory
{
    public static SettingsPageModel Page(SettingsContext context)
    {
        var state = context.App.Apps;
        var allItems = state.MemoryItems ?? [];
        var filtered = FilterByScope(allItems, state.MemoryScope);
        var discovered = state.MemoryScopes ?? [];
        var (scopeOptions, selectedScope) = BuildScopeOptions(discovered, state.MemoryScope);
        var leading = BuildLeading(state, allItems, filtered);
        var groups = new List<SettingsGroupModel>
        {
            BuildFilterGroup(state, allItems, filtered, discovered, scopeOptions, selectedScope),
            new("memory", "Memories", BuildItemRows(state, filtered), Description: "Owner rules, durable facts, and recalled episodes stored locally for this brain"),
            AppsMemoryForms.BuildAddGroup(),
            AppsMemoryForms.BuildManageGroup(state),
        };

        return new SettingsPageModel("apps-memory", "Ino's memory", "What Ino remembers about you and your work.", groups,
            BackLabel: "Apps", Back: _ => Sends(new SettingsGoBack()), Leading: leading);
    }

    private static (List<ComboBoxOption> Options, string Selected) BuildScopeOptions(string[] discovered, string current)
    {
        var options = new List<ComboBoxOption>
        {
            new("all", "All scopes"), new("owner-rules", "Owner rules"), new("facts", "Facts"),
            new("episodes", "Episodes"), new("experience:*", "All experiences (experience:*)"), new("repo:*", "All repositories (repo:*)"),
        };
        foreach (var scope in discovered)
        {
            if (options.All(o => !string.Equals(o.Id, scope, StringComparison.OrdinalIgnoreCase))) { options.Add(new(scope, scope)); }
        }

        var selected = options.Any(o => string.Equals(o.Id, current, StringComparison.OrdinalIgnoreCase)) ? current : "all";
        return (options, selected);
    }

    private static List<SettingsCustomField> BuildLeading(AppsSettingsState state, MemoryEntryView[] all, MemoryEntryView[] filtered)
    {
        var leading = new List<SettingsCustomField>();
        if (!string.IsNullOrWhiteSpace(state.Error)) { leading.Add(new(_ => new InfoBar("Memory error", state.Error ?? "", "error"))); }
        if (state.MemoryUndo is { } undo)
        {
            leading.Add(new(_ => new InfoBar("Memory deleted", $"Removed '{undo.Subject}'.", "info",
                Action: Kit.Button("Undo delete", new SettingsMemoryUndoDelete(), ButtonVariant.Primary, "undo-2", "memory:undo-delete", small: true))));
        }
        else if (!string.IsNullOrWhiteSpace(state.MemoryNotice))
        {
            leading.Add(new(_ => new InfoBar("Memory updated", state.MemoryNotice ?? "", "done")));
        }

        if (!state.MemoryAvailable) { leading.Add(new(_ => new InfoBar("Memory unavailable", "The AI memory neuron is not active in this host.", "warning"))); }
        var rules = all.Count(static i => !string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase) && !string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase));
        var facts = all.Count(static i => string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase));
        leading.Add(new(_ => Grid(
            3,
            Space.Sm,
            new MetricTileNode("memory-total", "settings", "Total Memories", $"{all.Length}", Delta: $"{filtered.Length} visible", DeltaTone: "neutral", StatusLabel: state.MemoryAvailable ? "Online" : "Offline", StatusTone: state.MemoryAvailable ? "done" : "working"),
            new MetricTileNode("memory-rules", "settings", "Owner Rules", $"{rules}", Delta: "Standing policies", DeltaTone: "done", StatusLabel: "Deterministic", StatusTone: "done"),
            new MetricTileNode("memory-facts", "settings", "Facts", $"{facts}", Delta: "Knowledge graph", DeltaTone: "accent", StatusLabel: "Indexed", StatusTone: "accent"))));
        return leading;
    }

    private static SettingsGroupModel BuildFilterGroup(
        AppsSettingsState state, MemoryEntryView[] all, MemoryEntryView[] filtered, string[] discovered, List<ComboBoxOption> options, string selected)
    {
        var pills = new List<Node>
        {
            ScopePill("all", "All", selected), ScopePill("owner-rules", "OwnerRules", selected), ScopePill("facts", "Facts", selected),
            ScopePill("episodes", "Episodes", selected), ScopePill("experience:*", "experience:*", selected), ScopePill("repo:*", "Per-Repo", selected),
        };
        pills.AddRange(discovered.Where(static s => s.StartsWith("experience:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("repo:", StringComparison.OrdinalIgnoreCase)).Take(6).Select(e => ScopePill(e, e, selected)));
        return new SettingsGroupModel("memory-filter", "Search & Scope", [
            new("memory:search", "Recall & filter") { Below = _ => (Field("Search", FieldKind.Search, "Search memories (recall & lexical)…", "memory:search-field") with { Value = state.MemoryQuery }).SendsOnChange(new SettingsMemorySearch()) },
            new("memory:scope-select", "Scope filter") { Below = ctx => VStack(
                Space.Sm,
                ctx.Children.ComboBox(SettingsControls.MemoryScope, "Scope", selected, options, Sends(new SettingsSelect(SettingsControls.MemoryScope)), true),
                HStack(Space.Xs, [.. pills])) },
        ], Trailing: _ => new Text($"{filtered.Length} of {all.Length}") { Tone = "muted", Tabular = true });
    }

    private static List<SettingsRowModel> BuildItemRows(AppsSettingsState state, MemoryEntryView[] filtered)
    {
        if (filtered.Length == 0)
        {
            return [new("memory:none", "No memories", Custom: new SettingsCustomField(ctx => new EmptyStateNode(
                string.IsNullOrWhiteSpace(ctx.App.Apps.MemoryQuery) ? "No memories in this scope" : "No matching memories",
                string.IsNullOrWhiteSpace(ctx.App.Apps.MemoryQuery) ? "Add a standing owner rule or durable fact below." : $"Nothing matched '{ctx.App.Apps.MemoryQuery}'.")))];
        }

        return
        [
            .. filtered.Select(item =>
            {
                var canEdit = !string.Equals(item.Kind, "episode", StringComparison.OrdinalIgnoreCase);
                var isEditing = canEdit && string.Equals(state.MemoryEditingId, item.Id, StringComparison.Ordinal);
                return new SettingsRowModel($"memory:item:{item.Id}", item.Subject, item.Text,
                    Control: _ => HStack(Space.Xs, [
                        StatusPill(string.Equals(item.Trust, "Owner", StringComparison.OrdinalIgnoreCase) ? StatusKind.Done : StatusKind.Idle,
                            $"{item.Kind} · {item.Scope} · p{item.Importance.ToString(CultureInfo.InvariantCulture)}"),
                        canEdit ? Kit.Button(isEditing ? "Close" : "Edit", new SettingsMemoryBeginEdit(item.Id), ButtonVariant.Ghost, "pencil", $"memory:edit:{item.Id}", small: true) : null,
                        Kit.Button("Delete", new SettingsMemoryDelete(item.Id), ButtonVariant.DangerSecondary, Icons.Trash2, $"memory:delete:{item.Id}", small: true),
                    ])) { Below = isEditing ? ctx => AppsMemoryForms.EditForm(ctx, item) : null };
            }),
        ];
    }

    private static Node ScopePill(string scopeId, string label, string activeScope)
    {
        var selected = string.Equals(scopeId, activeScope, StringComparison.OrdinalIgnoreCase);
        return Kit.Button(label, new SettingsMemorySetScope(scopeId), selected ? ButtonVariant.Primary : ButtonVariant.Ghost, key: $"memory:scope:{scopeId}", small: true);
    }

    internal static MemoryEntryView[] FilterByScope(MemoryEntryView[] items, string scope) => (scope ?? "all").Trim().ToLowerInvariant() switch
    {
        "" or "all" => items,
        "owner-rules" => [.. items.Where(static i => !string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase) && !string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase) && (string.Equals(i.Trust, "Owner", StringComparison.OrdinalIgnoreCase) || string.Equals(i.Kind, "rule", StringComparison.OrdinalIgnoreCase)))],
        "facts" => [.. items.Where(static i => string.Equals(i.Kind, "fact", StringComparison.OrdinalIgnoreCase))],
        "episodes" => [.. items.Where(static i => string.Equals(i.Kind, "episode", StringComparison.OrdinalIgnoreCase))],
        "experience:*" or "experience" => [.. items.Where(static i => i.Scope.StartsWith("experience:", StringComparison.OrdinalIgnoreCase))],
        "repo:*" or "repo" => [.. items.Where(static i => i.Scope.StartsWith("repo:", StringComparison.OrdinalIgnoreCase))],
        var s => [.. items.Where(i => string.Equals(i.Scope, s, StringComparison.OrdinalIgnoreCase))],
    };
}
