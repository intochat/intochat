using DigitalBrain.UI;

namespace IntoChat.OS.UI;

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

public static class OsMixStyles
{
    public static UiStyleBuilder PrimaryButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Accent)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.AccentStrong));
    }

    public static UiStyleBuilder SecondaryButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Secondary)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Subtle)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.Elevated));
    }

    public static UiStyleBuilder SoftButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.AccentTint)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.Accent));
    }

    public static UiStyleBuilder GhostButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Ghost)
            .Typography(UiTypography.Label)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.Subtle));
    }

    public static UiStyleBuilder DangerButton(bool small = false)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Danger)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Flat)
            .Motion(UiMotion.Snappy);
    }

    public static UiStyleBuilder ForButtonPreset(ButtonMixPreset preset, bool small = false) => preset switch
    {
        ButtonMixPreset.Primary => PrimaryButton(small),
        ButtonMixPreset.Soft => SoftButton(small),
        ButtonMixPreset.Ghost => GhostButton(small),
        ButtonMixPreset.Danger or ButtonMixPreset.DangerPrimary => DangerButton(small),
        ButtonMixPreset.Link => LinkAction(small),
        _ => SecondaryButton(small),
    };

    public static UiStyleBuilder HeroCta()
        => Mix.Style()
            .Tone(UiTone.Accent)
            .Typography(UiTypography.Label)
            .Elevation(UiElevation.Raised)
            .Motion(UiMotion.Spring)
            .OnHover(static s => s.Tone(UiTone.AccentStrong).Elevation(UiElevation.Floating))
            .OnPress(static s => s.Scale(0.97))
            .OnFocus(static s => s.Elevation(UiElevation.Floating));

    public static UiStyleBuilder FilterPill(bool selected)
        => selected
            ? Mix.Style()
                .Tone(UiTone.AccentTint)
                .Typography(UiTypography.Label)
                .Elevation(UiElevation.Flat)
                .Motion(UiMotion.Snappy)
                .OnHover(static s => s.Tone(UiTone.Accent))
                .OnPress(static s => s.Scale(0.97))
                .OnFocus(static s => s.Elevation(UiElevation.Subtle))
            : Mix.Style()
                .Tone(UiTone.Ghost)
                .Typography(UiTypography.Label)
                .Motion(UiMotion.Snappy)
                .OnHover(static s => s.Tone(UiTone.Subtle))
                .OnPress(static s => s.Scale(0.97));

    public static UiStyleBuilder LinkAction(bool small = true)
    {
        _ = small;
        return Mix.Style()
            .Tone(UiTone.Link)
            .Typography(UiTypography.Label)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.AccentTint))
            .OnPress(static s => s.Scale(0.97));
    }

    public static UiStyleBuilder IconButton()
        => Mix.Style()
            .Tone(UiTone.Ghost)
            .Motion(UiMotion.Snappy)
            .OnHover(static s => s.Tone(UiTone.Subtle))
            .OnPress(static s => s.Scale(0.94))
            .OnFocus(static s => s.Elevation(UiElevation.Subtle));

    public static UiStyleBuilder Card(bool accent = false, bool elevated = false)
    {
        _ = elevated;
        return Mix.Style()
            .Tone(accent ? UiTone.AccentTint : UiTone.Card)
            .Elevation(UiElevation.Flat);
    }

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
