using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

/// <summary>Semantic colour tones mirrored 1:1 by the client's <c>UiStyleMapper</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UiTone>))]
public enum UiTone
{
    /// <summary>Default surface tone.</summary>
    Default,

    /// <summary>Primary brand accent.</summary>
    Accent,

    /// <summary>Emphasised accent tone (for example hover states on accent controls).</summary>
    AccentStrong,

    /// <summary>Soft tinted accent surface.</summary>
    AccentTint,

    /// <summary>Positive / completion tone.</summary>
    Success,

    /// <summary>Warning / in-progress tone.</summary>
    Warning,

    /// <summary>Destructive / error tone.</summary>
    Danger,

    /// <summary>Recessed / subtle surface tone.</summary>
    Subtle,

    /// <summary>Card surface tone.</summary>
    Card,

    /// <summary>Page canvas tone.</summary>
    Canvas,

    /// <summary>Primary action tone.</summary>
    Primary,

    /// <summary>Secondary action tone.</summary>
    Secondary,

    /// <summary>Transparent ghost tone.</summary>
    Ghost,

    /// <summary>Link text tone.</summary>
    Link,

    /// <summary>Elevated surface tone.</summary>
    Elevated,
}

/// <summary>Semantic typography roles mirrored by the client's <c>UiStyleMapper</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UiTypography>))]
public enum UiTypography
{
    /// <summary>Large display headline.</summary>
    Display,

    /// <summary>Section heading.</summary>
    Heading,

    /// <summary>Card or control title.</summary>
    Title,

    /// <summary>Standard body copy.</summary>
    Body,

    /// <summary>Secondary caption text.</summary>
    Caption,

    /// <summary>Control label text.</summary>
    Label,

    /// <summary>Compact uppercase/tabular metadata text.</summary>
    Meta,
}

/// <summary>Semantic elevation tiers mapped to client box shadows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UiElevation>))]
public enum UiElevation
{
    /// <summary>No elevation shadow.</summary>
    Flat,

    /// <summary>Extra-subtle hairline lift.</summary>
    Subtle,

    /// <summary>Raised control or card shadow.</summary>
    Raised,

    /// <summary>Floating popover / toolbar shadow.</summary>
    Floating,

    /// <summary>Modal / sheet overlay shadow.</summary>
    Overlay,
}

/// <summary>Semantic motion curves and durations mirrored by <c>UiMotionPreset</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UiMotion>))]
public enum UiMotion
{
    /// <summary>Zero-duration immediate transition.</summary>
    Instant,

    /// <summary>Fast, crisp micro-interaction motion.</summary>
    Snappy,

    /// <summary>Balanced default transition.</summary>
    Standard,

    /// <summary>Longer emphasised transition.</summary>
    Expressive,

    /// <summary>Spring-curved tactile transition.</summary>
    Spring,
}

/// <summary>Entry point for authoring fluent <see cref="UiStyle"/> definitions with hover, press, and focus overrides.</summary>
public static class Mix
{
    /// <summary>Starts a new empty fluent style builder.</summary>
    public static UiStyleBuilder Style() => UiStyleBuilder.Empty;

    /// <summary>Starts a fluent style builder seeded with a legacy variant name (for example <c>"primary"</c> or <c>"secondary"</c>).</summary>
    /// <param name="variant">The style variant name.</param>
    public static UiStyleBuilder Style(string variant) => UiStyle.FromVariant(variant).ToBuilder();

    /// <summary>Starts a fluent style builder seeded from an existing <see cref="UiStyle"/>.</summary>
    /// <param name="baseStyle">The style to refine.</param>
    public static UiStyleBuilder Style(UiStyle baseStyle)
    {
        ArgumentNullException.ThrowIfNull(baseStyle);
        return baseStyle.ToBuilder();
    }
}

