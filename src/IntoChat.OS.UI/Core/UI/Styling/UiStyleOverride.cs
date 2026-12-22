using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

public sealed record UiStyleStateOverride
{
    public static UiStyleStateOverride Empty { get; } = new();

    [JsonPropertyName("tone")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Tone { get; init; }

    [JsonPropertyName("typography")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Typography { get; init; }

    [JsonPropertyName("elevation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Elevation { get; init; }

    [JsonPropertyName("icon")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    [JsonPropertyName("motion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Motion { get; init; }

    [JsonPropertyName("paddingX")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PaddingX { get; init; }

    [JsonPropertyName("paddingY")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PaddingY { get; init; }

    [JsonPropertyName("gap")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Gap { get; init; }

    [JsonPropertyName("radius")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Radius { get; init; }

    [JsonPropertyName("scale")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Scale { get; init; }

    [JsonIgnore]
    public bool IsEmpty =>
        Tone is null && Typography is null && Elevation is null && Icon is null && Motion is null
        && PaddingX is null && PaddingY is null && Gap is null && Radius is null && Scale is null;

    public UiStyleStateOverride Merge(UiStyleStateOverride? other)
    {
        if (other is null || other.IsEmpty) { return this; }
        return this with
        {
            Tone = other.Tone ?? Tone,
            Typography = other.Typography ?? Typography,
            Elevation = other.Elevation ?? Elevation,
            Icon = other.Icon ?? Icon,
            Motion = other.Motion ?? Motion,
            PaddingX = other.PaddingX ?? PaddingX,
            PaddingY = other.PaddingY ?? PaddingY,
            Gap = other.Gap ?? Gap,
            Radius = other.Radius ?? Radius,
            Scale = other.Scale ?? Scale,
        };
    }

    public UiStyleOverrideBuilder ToBuilder() => new(this);
}

public sealed record UiStyleOverrideBuilder
{
    private readonly UiStyleStateOverride _state;
    public static UiStyleOverrideBuilder Empty { get; } = new(UiStyleStateOverride.Empty);

    internal UiStyleOverrideBuilder(UiStyleStateOverride state) => _state = state;

    public UiStyleOverrideBuilder Tone(UiTone tone) => new(_state with { Tone = UiStyleWire.FormatEnum(tone) });
    public UiStyleOverrideBuilder Tone(string tone) => new(_state with { Tone = UiStyleWire.RequireToken(tone, nameof(tone)) });
    public UiStyleOverrideBuilder Typography(UiTypography typography) => new(_state with { Typography = UiStyleWire.FormatEnum(typography) });
    public UiStyleOverrideBuilder Typography(string typography) => new(_state with { Typography = UiStyleWire.RequireToken(typography, nameof(typography)) });
    public UiStyleOverrideBuilder Elevation(UiElevation elevation) => new(_state with { Elevation = UiStyleWire.FormatEnum(elevation) });
    public UiStyleOverrideBuilder Elevation(string elevation) => new(_state with { Elevation = UiStyleWire.RequireToken(elevation, nameof(elevation)) });
    public UiStyleOverrideBuilder Icon(string icon) => new(_state with { Icon = UiStyleWire.RequireToken(icon, nameof(icon)) });
    public UiStyleOverrideBuilder Motion(UiMotion motion) => new(_state with { Motion = UiStyleWire.FormatEnum(motion) });
    public UiStyleOverrideBuilder Motion(string motion) => new(_state with { Motion = UiStyleWire.RequireToken(motion, nameof(motion)) });
    public UiStyleOverrideBuilder Padding(double x, double y) => new(_state with { PaddingX = x, PaddingY = y });
    public UiStyleOverrideBuilder Padding(double all) => new(_state with { PaddingX = all, PaddingY = all });
    public UiStyleOverrideBuilder Gap(double gap) => new(_state with { Gap = gap });
    public UiStyleOverrideBuilder Radius(double radius) => new(_state with { Radius = radius });
    public UiStyleOverrideBuilder Scale(double scale) => new(_state with { Scale = scale });
    public UiStyleStateOverride Build() => _state;

    public static implicit operator UiStyleStateOverride(UiStyleOverrideBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Build();
    }
}
