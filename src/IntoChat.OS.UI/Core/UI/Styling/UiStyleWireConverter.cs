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
        if (string.IsNullOrWhiteSpace(value)) { throw new ArgumentException("Style token cannot be null or whitespace.", paramName); }
        return value.Trim();
    }

    internal static void WriteStyle(Utf8JsonWriter writer, UiStyle value)
    {
        if (value.IsVariantOnly) { writer.WriteStringValue(value.Variant); return; }
        writer.WriteStartObject();
        if (value.Variant is not null) { writer.WriteString("variant", value.Variant); }
        WriteCommonProperties(
            writer, value.Tone, value.Typography, value.Elevation, value.Icon, value.Motion,
            value.PaddingX, value.PaddingY, value.Gap, value.Radius, value.Scale);
        WriteOverride(writer, "hover", value.Hover);
        WriteOverride(writer, "press", value.Press);
        WriteOverride(writer, "focus", value.Focus);
        writer.WriteEndObject();
    }

    internal static UiStyle? ReadStyle(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null) { return null; }
        if (reader.TokenType == JsonTokenType.String) { return UiStyle.FromVariant(reader.GetString() ?? string.Empty); }
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException($"Expected string or object for UiStyle, got {reader.TokenType}."); }
        var state = default(TokenBuffer);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) { return state.ToStyle(); }
            if (reader.TokenType != JsonTokenType.PropertyName) { throw new JsonException($"Expected property name in UiStyle, got {reader.TokenType}."); }
            var name = reader.GetString();
            _ = reader.Read();
            state.ReadProperty(name, ref reader, allowStyleFields: true);
        }
        throw new JsonException("Unexpected end of JSON while reading UiStyle.");
    }

    private static void WriteOverride(Utf8JsonWriter writer, string propertyName, UiStyleStateOverride? stateOverride)
    {
        if (stateOverride is null || stateOverride.IsEmpty) { return; }
        writer.WritePropertyName(propertyName);
        writer.WriteStartObject();
        WriteCommonProperties(
            writer, stateOverride.Tone, stateOverride.Typography, stateOverride.Elevation, stateOverride.Icon,
            stateOverride.Motion, stateOverride.PaddingX, stateOverride.PaddingY, stateOverride.Gap,
            stateOverride.Radius, stateOverride.Scale);
        writer.WriteEndObject();
    }

    private static void WriteCommonProperties(
        Utf8JsonWriter writer, string? tone, string? typography, string? elevation, string? icon,
        string? motion, double? paddingX, double? paddingY, double? gap, double? radius, double? scale)
    {
        if (tone is not null) { writer.WriteString("tone", tone); }
        if (typography is not null) { writer.WriteString("typography", typography); }
        if (elevation is not null) { writer.WriteString("elevation", elevation); }
        if (icon is not null) { writer.WriteString("icon", icon); }
        if (motion is not null) { writer.WriteString("motion", motion); }
        if (paddingX is not null) { writer.WriteNumber("paddingX", paddingX.Value); }
        if (paddingY is not null) { writer.WriteNumber("paddingY", paddingY.Value); }
        if (gap is not null) { writer.WriteNumber("gap", gap.Value); }
        if (radius is not null) { writer.WriteNumber("radius", radius.Value); }
        if (scale is not null) { writer.WriteNumber("scale", scale.Value); }
    }

    private static UiStyleStateOverride? ReadOverride(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.Null) { return null; }
        if (reader.TokenType != JsonTokenType.StartObject) { throw new JsonException($"Expected object for UiStyleStateOverride, got {reader.TokenType}."); }
        var state = default(TokenBuffer);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) { return state.ToOverride(); }
            if (reader.TokenType != JsonTokenType.PropertyName) { throw new JsonException($"Expected property name in UiStyleStateOverride, got {reader.TokenType}."); }
            var name = reader.GetString();
            _ = reader.Read();
            state.ReadProperty(name, ref reader, allowStyleFields: false);
        }
        throw new JsonException("Unexpected end of JSON while reading UiStyleStateOverride.");
    }

    private static string? ReadNullableString(ref Utf8JsonReader reader) => reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
    private static double? ReadNullableDouble(ref Utf8JsonReader reader) => reader.TokenType == JsonTokenType.Null ? null : reader.GetDouble();

    private struct TokenBuffer
    {
        private string? _variant, _tone, _typography, _elevation, _icon, _motion;
        private double? _paddingX, _paddingY, _gap, _radius, _scale;
        private UiStyleStateOverride? _hover, _press, _focus;

        public void ReadProperty(string? name, ref Utf8JsonReader reader, bool allowStyleFields)
        {
            switch (name)
            {
                case "variant" when allowStyleFields: _variant = ReadNullableString(ref reader); break;
                case "tone": _tone = ReadNullableString(ref reader); break;
                case "typography": _typography = ReadNullableString(ref reader); break;
                case "elevation": _elevation = ReadNullableString(ref reader); break;
                case "icon": _icon = ReadNullableString(ref reader); break;
                case "motion": _motion = ReadNullableString(ref reader); break;
                case "paddingX" or "px": _paddingX = ReadNullableDouble(ref reader); break;
                case "paddingY" or "py": _paddingY = ReadNullableDouble(ref reader); break;
                case "gap": _gap = ReadNullableDouble(ref reader); break;
                case "radius": _radius = ReadNullableDouble(ref reader); break;
                case "scale": _scale = ReadNullableDouble(ref reader); break;
                case "hover" when allowStyleFields: _hover = ReadOverride(ref reader); break;
                case "press" when allowStyleFields: _press = ReadOverride(ref reader); break;
                case "focus" when allowStyleFields: _focus = ReadOverride(ref reader); break;
                default: reader.Skip(); break;
            }
        }

        public readonly UiStyle ToStyle() => new()
        {
            Variant = _variant,
            Tone = _tone,
            Typography = _typography,
            Elevation = _elevation,
            Icon = _icon,
            Motion = _motion,
            PaddingX = _paddingX,
            PaddingY = _paddingY,
            Gap = _gap,
            Radius = _radius,
            Scale = _scale,
            Hover = _hover is { IsEmpty: false } ? _hover : null,
            Press = _press is { IsEmpty: false } ? _press : null,
            Focus = _focus is { IsEmpty: false } ? _focus : null,
        };

        public readonly UiStyleStateOverride ToOverride() => new()
        {
            Tone = _tone,
            Typography = _typography,
            Elevation = _elevation,
            Icon = _icon,
            Motion = _motion,
            PaddingX = _paddingX,
            PaddingY = _paddingY,
            Gap = _gap,
            Radius = _radius,
            Scale = _scale,
        };
    }
}

public sealed class UiStyleJsonConverter : JsonConverter<UiStyle>
{
    public override UiStyle? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => UiStyleWire.ReadStyle(ref reader);

    public override void Write(Utf8JsonWriter writer, UiStyle value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        UiStyleWire.WriteStyle(writer, value);
    }
}

public sealed class UiStyleBuilderJsonConverter : JsonConverter<UiStyleBuilder>
{
    public override UiStyleBuilder? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => UiStyleWire.ReadStyle(ref reader)?.ToBuilder();

    public override void Write(Utf8JsonWriter writer, UiStyleBuilder value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        UiStyleWire.WriteStyle(writer, value.Build());
    }
}
