using System.Globalization;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;

internal static class AppsMemoryForms
{
    internal static SettingsGroupModel BuildAddGroup() => new("memory-add", "Remember new rule or fact",
    [
        new("memory:add-rule", "Standing owner rule", "Injected deterministically into matching scopes.",
            Below: ctx => ctx.Children.Form(SettingsControls.MemoryAddRuleForm, new FormProps(
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Testing convention", MaxLength: 120),
                    new FormInput("ruleText", "Rule", FormFieldKind.Multiline, Placeholder: "Always verify with xUnit before opening a PR.", MaxLength: 2048),
                    new FormInput("scope", "Scope", Value: "owner", Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "9", MaxLength: 4),
                ], "Add rule", AutomationName: "Add owner rule", OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryAddRuleForm))))),
        new("memory:add-fact", "Durable fact", "Stored in the local knowledge graph.",
            Below: ctx => ctx.Children.Form(SettingsControls.MemoryAddFactForm, new FormProps(
                [
                    new FormInput("subject", "Subject", Placeholder: "e.g. Primary stack", MaxLength: 120),
                    new FormInput("text", "Fact", FormFieldKind.Multiline, Placeholder: "Uses .NET 10 and Orleans 9.", MaxLength: 2048),
                    new FormInput("importance", "Importance (1-10)", FormFieldKind.Number, Value: "5", MaxLength: 4),
                ], "Add fact", AutomationName: "Add fact", OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryAddFactForm))))),
    ]);

    internal static SettingsGroupModel BuildManageGroup(AppsSettingsState state)
    {
        var rows = new List<SettingsRowModel>
        {
            new("memory:export-row", "JSON export", "Download or copy a complete snapshot of notes, facts, episodes, and graph edges.",
                Control: _ => HStack(Space.Xs)[
                    PrimaryButton("Export JSON", "download").Key("memory:export").Small().Sends(new SettingsMemoryExport()).ToNode(),
                    !string.IsNullOrWhiteSpace(state.MemoryExportJson) ? GhostButton("Hide JSON", "x").Key("memory:clear-export").Small().Sends(new SettingsMemoryClearExport()).ToNode() : null
                ]),
        };
        if (!string.IsNullOrWhiteSpace(state.MemoryExportJson))
        {
            rows.Add(new("memory:export-json", "Exported memory JSON", Custom: new SettingsCustomField(ctx => CodeFeatureBlock("Exported memory JSON", ctx.App.Apps.MemoryExportJson ?? "", "json", maxHeight: 300))));
        }

        rows.Add(new("memory:bulk-clear-row", "Clear all memories", "Type \"forget\" to permanently delete all stored rules, facts, and episodes.",
            Below: ctx => VStack(Space.Sm)[
                TextField("memory:clear-confirm-field", "Type forget to confirm").Key("memory:clear-confirm-input").Label("Confirmation").Value(ctx.App.Apps.MemoryClearConfirmation).SendsOnChange(Sends(new SettingsMemoryClearInput())),
                HStack(Space.Sm)[DangerPrimaryButton("Clear all memories", Icons.Trash2).Key("memory:bulk-clear").Small().Guard(SettingsRules.MemoryForgetConfirmationRule(ctx.App.Apps.MemoryClearConfirmation)).Sends(new SettingsMemoryBulkClear(ctx.App.Apps.MemoryClearConfirmation))]
            ]));
        return new SettingsGroupModel("memory-manage", "Export & Retention", rows);
    }

    internal static Node EditForm(SettingsContext context, MemoryEntryView item)
    {
        var isFact = string.Equals(item.Kind, "fact", StringComparison.OrdinalIgnoreCase);
        FormInput[] inputs = isFact
            ? [new("subject", "Subject", Value: item.Subject, MaxLength: 120), new("text", "Fact", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048), new("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4)]
            : [new("subject", "Subject", Value: item.Subject, MaxLength: 120), new("text", "Rule", FormFieldKind.Multiline, Value: item.Text, MaxLength: 2048), new("scope", "Scope", Value: item.Scope, Placeholder: "owner, global, repo:name, experience:name", MaxLength: 120), new("importance", "Importance (1-10)", FormFieldKind.Number, Value: item.Importance.ToString(CultureInfo.InvariantCulture), MaxLength: 4)];
        return VStack(Space.Sm)[
            context.Children.Form(SettingsControls.MemoryEditItemForm, new FormProps(inputs, "Save changes", AutomationName: $"Edit {item.Subject}", OnSubmit: Sends(new SettingsSubmitForm(SettingsControls.MemoryEditItemForm)))),
            GhostButton("Cancel edit", "x").Key("memory:edit-cancel").Small().Sends(new SettingsMemoryCancelEdit()).ToNode()
        ];
    }
}
