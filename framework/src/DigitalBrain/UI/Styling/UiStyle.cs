using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

[JsonConverter(typeof(UiStyleJsonConverter))]
public sealed record UiStyle
{
    public static UiStyle Empty { get; } = new();

    public string? Variant { get; init; }
    public string? Tone { get; init; }
    public string? Typography { get; init; }
    public string? Elevation { get; init; }
    public string? Icon { get; init; }
    public string? Motion { get; init; }
    public double? PaddingX { get; init; }
    public double? PaddingY { get; init; }
    public double? Gap { get; init; }
    public double? Radius { get; init; }
    public double? Scale { get; init; }
    public UiStyleStateOverride? Hover { get; init; }
    public UiStyleStateOverride? Press { get; init; }
    public UiStyleStateOverride? Focus { get; init; }

    [JsonIgnore]
    public bool HasStructuredProperties =>
        Tone is not null || Typography is not null || Elevation is not null || Icon is not null || Motion is not null
        || PaddingX is not null || PaddingY is not null || Gap is not null || Radius is not null || Scale is not null
        || (Hover is not null && !Hover.IsEmpty)
        || (Press is not null && !Press.IsEmpty)
        || (Focus is not null && !Focus.IsEmpty);

    [JsonIgnore]
    public bool IsVariantOnly => Variant is not null && !HasStructuredProperties;

    public static UiStyle FromVariant(string variant)
    {
        ArgumentNullException.ThrowIfNull(variant);
        return new UiStyle { Variant = variant };
    }

    public UiStyleBuilder ToBuilder() => new(this);

    public JsonElement ToWireJsonElement() => JsonSerializer.SerializeToElement(this, DigitalBrain.Invocation.RuntimeJsonContext.Default.UiStyle);

    public static UiStyle FromWireJsonElement(JsonElement? element, string fallbackVariant = "secondary")
    {
        if (element is null || element.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return FromVariant(fallbackVariant);
        }
        return element.Value.Deserialize(DigitalBrain.Invocation.RuntimeJsonContext.Default.UiStyle) ?? FromVariant(fallbackVariant);
    }

    public static implicit operator UiStyle(string variant) => FromVariant(variant);

    public static implicit operator UiStyle(UiStyleBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Build();
    }
}

[JsonConverter(typeof(UiStyleBuilderJsonConverter))]
public sealed record UiStyleBuilder
{
    private readonly UiStyle _style;
    public static UiStyleBuilder Empty { get; } = new(UiStyle.Empty);

    internal UiStyleBuilder(UiStyle style) => _style = style;

    public UiStyleBuilder Tone(UiTone tone) => new(_style with { Tone = UiStyleWire.FormatEnum(tone) });
    public UiStyleBuilder Tone(string tone) => new(_style with { Tone = UiStyleWire.RequireToken(tone, nameof(tone)) });
    public UiStyleBuilder Typography(UiTypography typography) => new(_style with { Typography = UiStyleWire.FormatEnum(typography) });
    public UiStyleBuilder Typography(string typography) => new(_style with { Typography = UiStyleWire.RequireToken(typography, nameof(typography)) });
    public UiStyleBuilder Elevation(UiElevation elevation) => new(_style with { Elevation = UiStyleWire.FormatEnum(elevation) });
    public UiStyleBuilder Elevation(string elevation) => new(_style with { Elevation = UiStyleWire.RequireToken(elevation, nameof(elevation)) });
    public UiStyleBuilder Icon(string icon) => new(_style with { Icon = UiStyleWire.RequireToken(icon, nameof(icon)) });
    public UiStyleBuilder Motion(UiMotion motion) => new(_style with { Motion = UiStyleWire.FormatEnum(motion) });
    public UiStyleBuilder Motion(string motion) => new(_style with { Motion = UiStyleWire.RequireToken(motion, nameof(motion)) });
    public UiStyleBuilder Padding(double x, double y) => new(_style with { PaddingX = x, PaddingY = y });
    public UiStyleBuilder Padding(double all) => new(_style with { PaddingX = all, PaddingY = all });
    public UiStyleBuilder Gap(double gap) => new(_style with { Gap = gap });
    public UiStyleBuilder Radius(double radius) => new(_style with { Radius = radius });
    public UiStyleBuilder Scale(double scale) => new(_style with { Scale = scale });

    public UiStyleBuilder OnHover(Func<UiStyleOverrideBuilder, UiStyleOverrideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var next = configure((_style.Hover ?? UiStyleStateOverride.Empty).ToBuilder()).Build();
        return new(_style with { Hover = next.IsEmpty ? null : next });
    }

    public UiStyleBuilder OnHover(UiStyleStateOverride stateOverride)
    {
        ArgumentNullException.ThrowIfNull(stateOverride);
        var next = (_style.Hover ?? UiStyleStateOverride.Empty).Merge(stateOverride);
        return new(_style with { Hover = next.IsEmpty ? null : next });
    }

    public UiStyleBuilder OnPress(Func<UiStyleOverrideBuilder, UiStyleOverrideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var next = configure((_style.Press ?? UiStyleStateOverride.Empty).ToBuilder()).Build();
        return new(_style with { Press = next.IsEmpty ? null : next });
    }

    public UiStyleBuilder OnPress(UiStyleStateOverride stateOverride)
    {
        ArgumentNullException.ThrowIfNull(stateOverride);
        var next = (_style.Press ?? UiStyleStateOverride.Empty).Merge(stateOverride);
        return new(_style with { Press = next.IsEmpty ? null : next });
    }

    public UiStyleBuilder OnFocus(Func<UiStyleOverrideBuilder, UiStyleOverrideBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var next = configure((_style.Focus ?? UiStyleStateOverride.Empty).ToBuilder()).Build();
        return new(_style with { Focus = next.IsEmpty ? null : next });
    }

    public UiStyleBuilder OnFocus(UiStyleStateOverride stateOverride)
    {
        ArgumentNullException.ThrowIfNull(stateOverride);
        var next = (_style.Focus ?? UiStyleStateOverride.Empty).Merge(stateOverride);
        return new(_style with { Focus = next.IsEmpty ? null : next });
    }

    public UiStyle Build() => _style;
}
