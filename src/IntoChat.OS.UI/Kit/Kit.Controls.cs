using DigitalBrain.UI;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    [DesignComponent(
        "Button",
        flutterSymbol: "UiMixButton",
        csharpSnippet: """PrimaryButton("{Label}") | SoftButton("{Label}") | GhostButton("{Label}")""",
        flutterTemplate: """UiMixButton(label: "{Label}", preset: UiMixButtonStyle.{Type}, onPressed: dispatch)""",
        CatalogKind = "button")]
    public static ButtonBuilder PrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Primary, ButtonTone.Accent, icon);

    [DesignComponent(
        "Control/Button",
        flutterSymbol: "UiMixButton",
        csharpSnippet: """Button("{Label}").Variant(ButtonVariant.{Variant}).Size(ControlSize.{Size})""",
        flutterTemplate: """UiMixButton(label: "{Label}", preset: UiMixButtonStyle.{Variant}, size: IcControlSize.{Size}, leading: {Leading}, trailing: {Trailing}, onPressed: dispatch)""",
        CatalogKind = "button")]
    public static ButtonBuilder Button(string label, string? icon = null)
        => new(label, ButtonMixPreset.Secondary, ButtonTone.Neutral, icon);

    public static ButtonBuilder SoftButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Soft, ButtonTone.Neutral, icon);

    public static ButtonBuilder GhostButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Ghost, ButtonTone.Neutral, icon);

    public static ButtonBuilder DangerButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Danger, ButtonTone.Neutral, icon);

    public static ButtonBuilder DangerPrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.DangerPrimary, ButtonTone.Neutral, icon);

    public static ButtonBuilder LinkButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Link, ButtonTone.Neutral, icon);

    [DesignComponent(
        "Control/IconButton",
        flutterSymbol: "UiMixIconButton",
        csharpSnippet: """IconButton(icon, tooltip: tooltip).Key(key).Sends(signal)""",
        flutterTemplate: """UiMixIconButton(icon: icon, tooltip: tooltip, active: isActive, onPressed: dispatch)""",
        CatalogKind = "iconButton")]
    [DesignComponent(
        "Overlay/Tooltip",
        flutterSymbol: "UiHoverHint",
        csharpSnippet: """IconButton(icon, tooltip: label).Key(key).Sends(signal)""",
        flutterTemplate: """UiHoverHint(message: label, shortcut: shortcut, child: child)""")]
    public static IconButtonBuilder IconButton(string icon, string tooltip) => new(icon, tooltip);

    [DesignComponent(
        "Control/Field",
        flutterSymbol: "UiMixField",
        csharpSnippet: """TextField(label, placeholder).Key(key).Value(value)""",
        flutterTemplate: """UiMixField(label: label, controller: controller, placeholder: placeholder, prefix: {Prefix}, suffix: {Suffix})""",
        CatalogKind = "field")]
    [DesignComponent(
        "Input",
        flutterSymbol: "UiMixField",
        csharpSnippet: """TextField("{Label}").Key("key").Value(state.Value)""",
        flutterTemplate: """UiMixField(label: "{Label}", placeholder: "{Label}")""")]
    public static FieldBuilder TextField(string label, string? placeholder = null)
        => new(label, FieldKind.Text, placeholder);

    public static FieldBuilder MultilineField(string label, string? placeholder = null)
        => new(label, FieldKind.Multiline, placeholder);

    public static FieldBuilder NumberField(string label, string? placeholder = null)
        => new(label, FieldKind.Number, placeholder);

    public static FieldBuilder SearchField(string placeholder = "Search…", string label = "Search")
        => new(label, FieldKind.Search, placeholder);

    public static FieldBuilder SecretField(string label, string? placeholder = null)
        => new(label, FieldKind.Secret, placeholder);

    [DesignComponent(
        "Control/InlineSave",
        flutterSymbol: "UiInlineSave",
        csharpSnippet: """InlineSaveField(label, placeholder, state, saveLabel).Key(key).Value(value).Sends(signal)""",
        flutterTemplate: """UiInlineSave(label: label, controller: controller, state: IcInlineSaveState.{State}, onSave: save)""")]
    public static FieldBuilder InlineSaveField(string label, string? placeholder = null, string state = "dirty", string saveLabel = "Save")
        => new FieldBuilder(label, FieldKind.Text, placeholder).InlineSave(state, saveLabel);
}
