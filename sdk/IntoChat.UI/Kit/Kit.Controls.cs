
namespace IntoChat.UI;

public static partial class Kit
{
    public static ButtonBuilder PrimaryButton(string label, string? icon = null)
        => new(label, ButtonVariant.Primary, ButtonTone.Accent, icon);

    public static ButtonBuilder Button(string label, string? icon = null)
        => new(label, ButtonVariant.Secondary, ButtonTone.Neutral, icon);

    public static ButtonBuilder SoftButton(string label, string? icon = null)
        => new(label, ButtonVariant.Soft, ButtonTone.Neutral, icon);

    public static ButtonBuilder GhostButton(string label, string? icon = null)
        => new(label, ButtonVariant.Ghost, ButtonTone.Neutral, icon);

    public static ButtonBuilder DangerButton(string label, string? icon = null)
        => new(label, ButtonVariant.DangerSecondary, ButtonTone.Neutral, icon);

    public static ButtonBuilder DangerPrimaryButton(string label, string? icon = null)
        => new(label, ButtonVariant.DangerPrimary, ButtonTone.Neutral, icon);

    public static ButtonBuilder LinkButton(string label, string? icon = null)
        => new(label, ButtonVariant.Link, ButtonTone.Neutral, icon);

    public static ButtonBuilder FilterPill(string label, bool selected, string? icon = null)
        => new(label, selected ? ButtonVariant.Primary : ButtonVariant.Ghost, selected ? ButtonTone.Accent : ButtonTone.Neutral, icon, small: true);

    public static IconButtonBuilder IconButton(string icon, string tooltip) => new(icon, tooltip);

    public static FieldBuilder Field(string label, FieldKind kind = FieldKind.Text, string? placeholder = null)
        => new(label, kind, placeholder);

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
