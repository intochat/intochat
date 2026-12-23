
namespace IntoChat.UI;

public static partial class Kit
{
    public static ButtonBuilder PrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Primary, ButtonTone.Accent, icon);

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

    public static IconButtonBuilder IconButton(string icon, string tooltip) => new(icon, tooltip);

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

    public static FieldBuilder InlineSaveField(string label, string? placeholder = null, string state = "dirty", string saveLabel = "Save")
        => new FieldBuilder(label, FieldKind.Text, placeholder).InlineSave(state, saveLabel);
}
