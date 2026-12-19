using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[JsonConverter(typeof(JsonStringEnumConverter<UiTone>))]
public enum UiTone
{
    Default,

    Accent,

    AccentStrong,

    AccentTint,

    Success,

    Warning,

    Danger,

    Subtle,

    Card,

    Canvas,

    Primary,

    Secondary,

    Ghost,

    Link,

    Elevated,
}

[JsonConverter(typeof(JsonStringEnumConverter<UiTypography>))]
public enum UiTypography
{
    Display,

    Heading,

    Title,

    Body,

    Caption,

    Label,

    Meta,
}

[JsonConverter(typeof(JsonStringEnumConverter<UiElevation>))]
public enum UiElevation
{
    Flat,

    Subtle,

    Raised,

    Floating,

    Overlay,
}

[JsonConverter(typeof(JsonStringEnumConverter<UiMotion>))]
public enum UiMotion
{
    Instant,

    Snappy,

    Standard,

    Expressive,

    Spring,
}

public static class Mix
{
    public static UiStyleBuilder Style() => UiStyleBuilder.Empty;

    public static UiStyleBuilder Style(string variant) => UiStyle.FromVariant(variant).ToBuilder();

    public static UiStyleBuilder Style(UiStyle baseStyle)
    {
        ArgumentNullException.ThrowIfNull(baseStyle);
        return baseStyle.ToBuilder();
    }
}

