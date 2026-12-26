using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI;
using System.Globalization;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Apps;

internal static class AppsMemoryForms
{
    internal static SettingsGroupModel BuildAddGroup() => new("memory-add", "Remember new rule or fact",
    [
        new("memory:add-rule", "Standing owner rule", "Injected deterministically into matching scopes.")
        {
            Below = ctx => ctx.Children.Form(SettingsControls.MemoryAddRuleForm,
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Testing convention", MaxLength: 120),
                    new FormInput("ruleText", "Rule", FormFieldKind.Multiline, Placeholder: "Always verify with xUnit before opening a PR.", MaxLength: 2048),
                    new FormInput("scope", "Scope", Value: "owner", Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "9", MaxLength: 4),
                ], "Add rule", "Add owner rule", Sends(new SettingsSubmitForm(SettingsControls.MemoryAddRuleForm)), true),
        },
        new("memory:add-fact", "Durable fact", "Stored in the local knowledge graph.")
        {
            Below = ctx => ctx.Children.Form(SettingsControls.MemoryAddFactForm,
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Primary stack", MaxLength: 120),
                    new FormInput("text", "Fact", FormFieldKind.Multiline, Placeholder: "Uses .NET 10 and Orleans 9.", MaxLength: 2048),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "5", MaxLength: 4),
                ], "Add fact", "Add fact", Sends(new SettingsSubmitForm(SettingsControls.MemoryAddFactForm)), true),
        },
    ]);

    internal static SettingsGroupModel BuildManageGroup(AppsSettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("memory:export-row", "JSON export", "Download or copy a complete snapshot of notes, facts, episodes, and graph edges.",
                Control: _ => HStack(
                    Space.Xs,
                    Kit.Button("Export JSON", new SettingsMemoryExport(), ButtonVariant.Primary, "download", "memory:export", small: true),
                    !string.IsNullOrWhiteSpace(state.MemoryExportJson) ? Kit.Button("Hide JSON", new SettingsMemoryClearExport(), ButtonVariant.Ghost, "x", "memory:clear-export", small: true) : null)),
        };
        if (!string.IsNullOrWhiteSpace(state.MemoryExportJson))
        {
            rows.Add(new("memory:export-json", "Exported memory JSON", Custom: new SettingsCustomField(ctx => new CodeBlockNode(ctx.App.Apps.MemoryExportJson ?? "", "json", "Exported memory JSON", MaxHeight: 300))));
        }

        rows.Add(new("memory:bulk-clear-row", "Clear all memories", "Type \"forget\" to permanently delete all stored rules, facts, and episodes.") { Below = ctx => VStack(
                Space.Sm,
                (Field("Confirmation", FieldKind.Text, "Type forget to confirm", "memory:clear-confirm-input") with { Label = "Confirmation", Value = ctx.App.Apps.MemoryClearConfirmation }).SendsOnChange(new SettingsMemoryClearInput()),
                HStack(Space.Sm, Kit.Button("Clear all memories", new SettingsMemoryBulkClear(ctx.App.Apps.MemoryClearConfirmation), ButtonVariant.DangerPrimary, Icons.Trash2, "memory:bulk-clear", small: true).Guard(SettingsRules.MemoryForgetConfirmationRule(ctx.App.Apps.MemoryClearConfirmation)))) });
        return new SettingsGroupModel("memory-manage", "Export & Retention", rows);
    }

    internal static Node EditForm(SettingsContext context, MemoryEntryView item)
    {
        var isFact = string.Equals(item.Kind, "fact", StringComparison.OrdinalIgnoreCase);
        FormInput[] inputs = isFact
            ? [new("subject", "Subject", Value: item.Subject, MaxLength: 120), new("text", "Fact", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048), new("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4)]
            : [new("subject", "Subject", Value: item.Subject, MaxLength: 120), new("text", "Rule", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048), new("scope", "Scope", Value: item.Scope, Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120), new("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4)];
        return VStack(
            Space.Sm,
            context.Children.Form(SettingsControls.MemoryEditItemForm, inputs, "Save changes", $"Edit {item.Subject}", Sends(new SettingsSubmitForm(SettingsControls.MemoryEditItemForm)), true),
            Kit.Button("Cancel edit", new SettingsMemoryCancelEdit(), ButtonVariant.Ghost, "x", "memory:edit-cancel", small: true));
    }
}
