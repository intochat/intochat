using DigitalBrain.UI;

namespace IntoChat.OS.UI;

/// <summary>Semantic button style presets emitted as typed <see cref="Mix.Style()"/> token blocks.</summary>
public enum ButtonMixPreset
{
    Primary,
    Secondary,
    Soft,
    Ghost,
    DangerPrimary,
    Danger,
    Link,
}

/// <summary>
/// Pure semantic <see cref="Mix.Style()"/> token definitions for IntoChat OS surfaces and controls.
/// Pixel geometry (padding, radius, height, density) is owned exclusively by Flutter's <c>UiMixTokens</c> and <c>UiTokens</c>.
/// </summary>
public static class OsMixStyles
{
    /// <summary>Single primary CTA style of a surface (semantic tokens only).</summary>
    public static UiStyleBuilder PrimaryButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Accent)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.AccentStrong));
    }

    /// <summary>Standard secondary desktop action button (semantic tokens only).</summary>
    public static UiStyleBuilder SecondaryButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Secondary)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Subtle)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.Elevated));
    }

    /// <summary>Soft accent-tinted action button (semantic tokens only).</summary>
    public static UiStyleBuilder SoftButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.AccentTint)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.Accent));
    }

    /// <summary>Quiet borderless toolbar/inline action button (semantic tokens only).</summary>
    public static UiStyleBuilder GhostButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Ghost)
            .Typography(UiTypography.Label)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.Subtle));
    }

    /// <summary>Destructive action button with danger tone (semantic tokens only).</summary>
    public static UiStyleBuilder DangerButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Danger)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy);
    }

    /// <summary>Returns the canonical semantic <see cref="UiStyleBuilder"/> for a <see cref="ButtonMixPreset"/>.</summary>
    public static UiStyleBuilder ForButtonPreset(ButtonMixPreset preset, bool small = false) => preset switch
    {
        ButtonMixPreset.Primary => PrimaryButton(small),
        ButtonMixPreset.Soft => SoftButton(small),
        ButtonMixPreset.Ghost => GhostButton(small),
        ButtonMixPreset.Danger or ButtonMixPreset.DangerPrimary => DangerButton(small),
        ButtonMixPreset.Link => LinkAction(small),
        _ => SecondaryButton(small),
    };

    /// <summary>High-emphasis hero call-to-action with spring motion and floating hover lift.</summary>
    public static UiStyleBuilder HeroCta()
        => Mix.Style()
            .Tone(UiTone.Accent)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Raised)
            .Motion(UiMotion.Spring)
            .OnHover(s => s.Tone(UiTone.AccentStrong).Elevation(UiElevation.Floating))
            .OnPress(s => s.Scale(0.97))
            .OnFocus(s => s.Elevation(UiElevation.Floating));

    /// <summary>Selectable pill button for segmented filters, view switches, and tab strips.</summary>
    public static UiStyleBuilder FilterPill(bool selected)
        => selected
            ? Mix.Style()
                .Tone(UiTone.AccentTint)
                .Typography(UiTypography.Label)
                .Elevation(UiElevation.Flat)
                .Motion(UiMotion.Snappy)
                .OnHover(s => s.Tone(UiTone.Accent))
                .OnPress(s => s.Scale(0.97))
                .OnFocus(s => s.Elevation(UiElevation.Subtle))
            : Mix.Style()
                .Tone(UiTone.Ghost)
                .Typography(UiTypography.Label)
                .Motion(UiMotion.Snappy)
                .OnHover(s => s.Tone(UiTone.Subtle))
                .OnPress(s => s.Scale(0.97));

    /// <summary>Compact inline navigation or cross-app link button.</summary>
    public static UiStyleBuilder LinkAction(bool small = true)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Link)
            .Typography(UiTypography.Label)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.AccentTint))
            .OnPress(s => s.Scale(0.97));
    }

    /// <summary>Icon-only toolbar / chrome button with snappy micro-scale press feedback.</summary>
    public static UiStyleBuilder IconButton()
        => Mix.Style()
            .Tone(UiTone.Ghost)
            .Motion(UiMotion.Snappy)
            .OnHover(s => s.Tone(UiTone.Subtle))
            .OnPress(s => s.Scale(0.94))
            .OnFocus(s => s.Elevation(UiElevation.Subtle));

    /// <summary>Structured card container style with flat semantic tokens.</summary>
    public static UiStyleBuilder Card(bool accent = false, bool elevated = false)
    {
        _ = elevated;
        return Mix.Style()
            .Tone(accent ? UiTone.AccentTint : UiTone.Card)
            .Elevation(UiElevation.Flat);
    }

    /// <summary>Structured surface container style aligned with <see cref="SurfaceKind"/>.</summary>
    public static UiStyleBuilder Surface(string kind = SurfaceKind.Elevated, double padding = 18)
    {
        _ = padding;
        return kind switch
        {
            SurfaceKind.Recessed or SurfaceKind.Subtle => Mix.Style()
                .Tone(UiTone.Subtle)
                .Elevation(UiElevation.Flat),
            _ => Mix.Style()
                .Tone(UiTone.Elevated)
                .Elevation(UiElevation.Flat),
        };
    }
}
