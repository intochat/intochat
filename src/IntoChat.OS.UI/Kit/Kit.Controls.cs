using DigitalBrain.UI;
using IntoChat.OS.UI.Dispatch;

namespace IntoChat.OS.UI;

public static partial class Kit
{
    // ── Interactive Controls ─────────────────────────────────────────────────

    /// <summary>The single primary CTA button of a surface (typed <see cref="Mix.Style()"/> accent CTA).</summary>
    public static ButtonBuilder PrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Primary, tone: ButtonTone.Accent, icon: icon);

    /// <summary>Standard secondary button (typed semantic secondary action).</summary>
    public static ButtonBuilder Button(string label, string? icon = null)
        => new(label, ButtonMixPreset.Secondary, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Soft accent-tinted button (<see cref="ButtonVariant.Soft"/>).</summary>
    public static ButtonBuilder SoftButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Soft, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Quiet borderless ghost button (<see cref="ButtonVariant.Ghost"/>).</summary>
    public static ButtonBuilder GhostButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Ghost, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Framed destructive action button (<see cref="ButtonVariant.DangerSecondary"/>).</summary>
    public static ButtonBuilder DangerButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Danger, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Solid high-emphasis destructive action button (<see cref="ButtonVariant.DangerPrimary"/>).</summary>
    public static ButtonBuilder DangerPrimaryButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.DangerPrimary, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>Inline text link button (<see cref="ButtonVariant.Link"/>).</summary>
    public static ButtonBuilder LinkButton(string label, string? icon = null)
        => new(label, ButtonMixPreset.Link, tone: ButtonTone.Neutral, icon: icon);

    /// <summary>An icon-only button; <paramref name="tooltip"/> says what it does (name it: <c>IconButton(icon, tooltip: "...")</c>).</summary>
    public static IconButtonBuilder IconButton(string icon, string tooltip) => new(icon, tooltip);

    /// <summary>Single-line editable text field (<see cref="FieldKind.Text"/>).</summary>
    public static FieldBuilder TextField(string label, string? placeholder = null)
        => new(label, FieldKind.Text, placeholder);

    /// <summary>Multiline text editor field (<see cref="FieldKind.Multiline"/>).</summary>
    public static FieldBuilder MultilineField(string label, string? placeholder = null)
        => new(label, FieldKind.Multiline, placeholder);

    /// <summary>Numeric input field (<see cref="FieldKind.Number"/>).</summary>
    public static FieldBuilder NumberField(string label, string? placeholder = null)
        => new(label, FieldKind.Number, placeholder);

    /// <summary>Search input box (<see cref="FieldKind.Search"/>).</summary>
    public static FieldBuilder SearchField(string placeholder = "Search…", string label = "Search")
        => new(label, FieldKind.Search, placeholder);

    /// <summary>Masked secret/API-key field (<see cref="FieldKind.Secret"/>), never echoed back.</summary>
    public static FieldBuilder SecretField(string label, string? placeholder = null)
        => new(label, FieldKind.Secret, placeholder);

    /// <summary>Single-field inline edit-and-save input (<c>FigCraft</c> <c>Control/InlineSave</c>, <c>DESIGN.md</c> §11.4).</summary>
    public static FieldBuilder InlineSaveField(string label, string? placeholder = null, string state = "dirty", string saveLabel = "Save")
        => new FieldBuilder(label, FieldKind.Text, placeholder).InlineSave(state, saveLabel);

}
