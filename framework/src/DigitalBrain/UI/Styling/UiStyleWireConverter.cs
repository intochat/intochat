using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.UI;

internal static class UiStyleWire
{
    internal static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    internal static string FormatEnum<TEnum>(TEnum value) where TEnum : struct, Enum
        => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    internal static string RequireToken(string value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Style token cannot be null or whitespace.", paramName);
        }

        return value.Trim();
    }

    internal static void WriteStyle(Utf8JsonWriter writer, UiStyle value)
    {
        if (value.IsVariantOnly)
        {
            writer.WriteStringValue(value.Variant);
            return;
        }

        writer.WriteStartObject();
        if (value.Variant is not null)
        {
            writer.WriteString("variant", value.Variant);
        }

        WriteCommonProperties(
            writer,
            value.Tone,
            value.Typography,
            value.Elevation,
            value.Icon,
            value.Motion,
            value.PaddingX,
            value.PaddingY,
            value.Gap,
            value.Radius,
            value.Scale);

        WriteOverride(writer, "hover", value.Hover);
        WriteOverride(writer, "press", value.Press);
        WriteOverride(writer, "focus", value.Focus);
        writer.WriteEndObject();
    }

    internal static UiStyle? ReadStyle(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return UiStyle.FromVariant(reader.GetString() ?? string.Empty);
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected string or object for UiStyle, got {reader.TokenType}.");
        }

        string? variant = null;
        string? tone = null;
        string? typography = null;
        string? elevation = null;
        string? icon = null;
        string? motion = null;
        double? paddingX = null;
        double? paddingY = null;
        double? gap = null;
        double? radius = null;
        double? scale = null;
        UiStyleStateOverride? hover = null;
        UiStyleStateOverride? press = null;
        UiStyleStateOverride? focus = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new UiStyle
                {
                    Variant = variant,
                    Tone = tone,
                    Typography = typography,
                    Elevation = elevation,
                    Icon = icon,
                    Motion = motion,
                    PaddingX = paddingX,
                    PaddingY = paddingY,
                    Gap = gap,
                    Radius = radius,
                    Scale = scale,
                    Hover = hover is { IsEmpty: false } ? hover : null,
                    Press = press is { IsEmpty: false } ? press : null,
                    Focus = focus is { IsEmpty: false } ? focus : null,
                };
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected property name in UiStyle, got {reader.TokenType}.");
            }

            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "variant":
                    variant = ReadNullableString(ref reader);
                    break;
                case "tone":
                    tone = ReadNullableString(ref reader);
                    break;
                case "typography":
                    typography = ReadNullableString(ref reader);
                    break;
                case "elevation":
                    elevation = ReadNullableString(ref reader);
                    break;
                case "icon":
                    icon = ReadNullableString(ref reader);
                    break;
                case "motion":
                    motion = ReadNullableString(ref reader);
                    break;
                case "paddingX":
                case "px":
                    paddingX = ReadNullableDouble(ref reader);
                    break;
                case "paddingY":
                case "py":
                    paddingY = ReadNullableDouble(ref reader);
                    break;
                case "gap":
                    gap = ReadNullableDouble(ref reader);
                    break;
                case "radius":
                    radius = ReadNullableDouble(ref reader);
                    break;
                case "scale":
                    scale = ReadNullableDouble(ref reader);
                    break;
                case "hover":
                    hover = ReadOverride(ref reader);
                    break;
                case "press":
                    press = ReadOverride(ref reader);
                    break;
                case "focus":
                    focus = ReadOverride(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        throw new JsonException("Unexpected end of JSON while reading UiStyle.");
    }

    private static void WriteOverride(Utf8JsonWriter writer, string propertyName, UiStyleStateOverride? stateOverride)
    {
        if (stateOverride is null || stateOverride.IsEmpty)
        {
            return;
        }

        writer.WritePropertyName(propertyName);
        writer.WriteStartObject();
        WriteCommonProperties(
            writer,
            stateOverride.Tone,
            stateOverride.Typography,
            stateOverride.Elevation,
            stateOverride.Icon,
            stateOverride.Motion,
            stateOverride.PaddingX,
            stateOverride.PaddingY,
            stateOverride.Gap,
            stateOverride.Radius,
            stateOverride.Scale);
        writer.WriteEndObject();
    }

    private static void WriteCommonProperties(
        Utf8JsonWriter writer,
        string? tone,
        string? typography,
        string? elevation,
        string? icon,
        string? motion,
        double? paddingX,
        double? paddingY,
        double? gap,
        double? radius,
        double? scale)
    {
        if (tone is not null) writer.WriteString("tone", tone);
        if (typography is not null) writer.WriteString("typography", typography);
        if (elevation is not null) writer.WriteString("elevation", elevation);
        if (icon is not null) writer.WriteString("icon", icon);
        if (motion is not null) writer.WriteString("motion", motion);
        if (paddingX is not null) writer.WriteNumber("paddingX", paddingX.Value);
        if (paddingY is not null) writer.WriteNumber("paddingY", paddingY.Value);
        if (gap is not null) writer.WriteNumber("gap", gap.Value);
        if (radius is not null) writer.WriteNumber("radius", radius.Value);
        if (scale is not null) writer.WriteNumber("scale", scale.Value);
    }

    private static UiStyleStateOverride? ReadOverride(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected object for UiStyleStateOverride, got {reader.TokenType}.");
        }

        string? tone = null;
        string? typography = null;
        string? elevation = null;
        string? icon = null;
        string? motion = null;
        double? paddingX = null;
        double? paddingY = null;
        double? gap = null;
        double? radius = null;
        double? scale = null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                return new UiStyleStateOverride
                {
                    Tone = tone,
                    Typography = typography,
                    Elevation = elevation,
                    Icon = icon,
                    Motion = motion,
                    PaddingX = paddingX,
                    PaddingY = paddingY,
                    Gap = gap,
                    Radius = radius,
                    Scale = scale,
                };
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected property name in UiStyleStateOverride, got {reader.TokenType}.");
            }

            var name = reader.GetString();
            reader.Read();
            switch (name)
            {
                case "tone":
                    tone = ReadNullableString(ref reader);
                    break;
                case "typography":
                    typography = ReadNullableString(ref reader);
                    break;
                case "elevation":
                    elevation = ReadNullableString(ref reader);
                    break;
                case "icon":
                    icon = ReadNullableString(ref reader);
                    break;
                case "motion":
                    motion = ReadNullableString(ref reader);
                    break;
                case "paddingX":
                case "px":
                    paddingX = ReadNullableDouble(ref reader);
                    break;
                case "paddingY":
                case "py":
                    paddingY = ReadNullableDouble(ref reader);
                    break;
                case "gap":
                    gap = ReadNullableDouble(ref reader);
                    break;
                case "radius":
                    radius = ReadNullableDouble(ref reader);
                    break;
                case "scale":
                    scale = ReadNullableDouble(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        throw new JsonException("Unexpected end of JSON while reading UiStyleStateOverride.");
    }

    private static string? ReadNullableString(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Null ? null : reader.GetString();

    private static double? ReadNullableDouble(ref Utf8JsonReader reader) =>
        reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();
}

/// <summary>Serializes <see cref="UiStyle"/> as either a plain variant string or a compact JSON style block.</summary>
public sealed class UiStyleJsonConverter : JsonConverter<UiStyle>
{
    /// <inheritdoc />
    public override UiStyle? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => UiStyleWire.ReadStyle(ref reader);

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, UiStyle value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        UiStyleWire.WriteStyle(writer, value);
    }
}

/// <summary>Serializes <see cref="UiStyleBuilder"/> identically to its materialized <see cref="UiStyle"/>.</summary>
public sealed class UiStyleBuilderJsonConverter : JsonConverter<UiStyleBuilder>
{
    /// <inheritdoc />
    public override UiStyleBuilder? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => UiStyleWire.ReadStyle(ref reader)?.ToBuilder();

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, UiStyleBuilder value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        UiStyleWire.WriteStyle(writer, value.Build());
    }
}
