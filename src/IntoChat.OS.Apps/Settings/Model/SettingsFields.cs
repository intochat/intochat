using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Model;

// A field owns its label and its control owns none. A page built from fields cannot print
// the same label twice, which is the shape the hand-built rows kept producing.

internal abstract record SettingsField(string Id, string Label, string? Help = null);

internal sealed record ChoiceField(
    string Id,
    string Label,
    string? Help,
    string Key,
    string? SelectedId,
    IReadOnlyList<ComboBoxOption> Options,
    bool Managed = false) : SettingsField(Id, Label, Help);

internal sealed record ToggleField(
    string Id,
    string Label,
    string? Help,
    string Key,
    bool IsOn,
    bool Managed = false,
    Command? OnChange = null) : SettingsField(Id, Label, Help);

internal sealed record FormField(
    string Id,
    string Label,
    string? Help,
    string FormKey,
    FormProps Form) : SettingsField(Id, Label, Help);

/// <summary>A row whose control is already a node (a status pill, a button row) but still carries one label.</summary>
internal sealed record ActionField(
    string Id,
    string Label,
    string? Help,
    Func<SettingsContext, Node> Control) : SettingsField(Id, Label, Help);

internal static class SettingsFields
{
    /// <summary>Builds one group from fields: every field becomes a row with its control at the trailing edge.</summary>
    public static SettingsGroupModel Group(
        string id,
        string title,
        SettingsContext context,
        IReadOnlyList<SettingsField> fields,
        string? description = null,
        Func<SettingsContext, Node?>? trailing = null)
        => new(id, title, [.. fields.Select(field => Row(field, context))], description, trailing);

    public static SettingsRowModel Row(SettingsField field, SettingsContext context)
    {
        ArgumentNullException.ThrowIfNull(field);
        return new SettingsRowModel(
            field.Id,
            field.Label,
            field.Help,
            Control: _ => Control(field, context),
            Below: _ => field is FormField form ? context.Children.Form(form.FormKey, form.Form) : null);
    }

    private static Node? Control(SettingsField field, SettingsContext context) => field switch
    {
        ChoiceField choice => context.Children.ComboBox(choice.Key, new ComboBoxProps(
            string.Empty,
            choice.Options,
            IsEnabled: !choice.Managed,
            AutomationName: choice.Label,
            SelectedId: choice.SelectedId)),
        ToggleField toggle => context.Children.ToggleSwitch(toggle.Key, new ToggleSwitchProps(
            string.Empty,
            IsEnabled: !toggle.Managed,
            AutomationName: toggle.Label,
            IsOn: toggle.IsOn,
            OnChange: toggle.OnChange)),
        ActionField action => action.Control(context),
        _ => null,
    };
}
