using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.OS.Modules.Infrastructure.Common;

namespace IntoChat.OS.Modules.ClickHouse;

internal static class ClickHouseCells
{
    public const int MaxTextLength = 4000;
    private static readonly JsonElement Null = ParseJsonElement("null");
    private static readonly JsonElement TrueCell = ParseJsonElement("true");
    private static readonly JsonElement FalseCell = ParseJsonElement("false");

    private static JsonElement ParseJsonElement(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        return doc.RootElement.Clone();
    }

    public static JsonElement ToCell(object? value, string tableType, string? clickHouseType = null)
    {
        if (value is null or DBNull) { return Null; }
        return tableType switch
        {
            ClickHouseTypeMap.Number => NumberCell(value),
            ClickHouseTypeMap.Boolean => value is bool flag ? (flag ? TrueCell : FalseCell) : TextCell(value, clickHouseType),
            ClickHouseTypeMap.Date => DateCell(value),
            _ => TextCell(value, clickHouseType),
        };
    }

    private static JsonElement NumberCell(object value) => value switch
    {
        float single => FloatingCell(double.Parse(single.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)),
        double floating => FloatingCell(floating),
        decimal exact => DecimalCell(exact),
        byte or sbyte or short or ushort or int or uint or long => DecimalCell(Convert.ToDecimal(value, CultureInfo.InvariantCulture)),
        ulong unsigned => unsigned > (ulong)SqlCellFormatter.MaxSafeJsonInteger ? TextCell(value) : DecimalCell(unsigned),
        BigInteger big => !SqlCellFormatter.IsSafeJsonInteger(big) ? TextCell(value) : DecimalCell((decimal)big),
        _ => TextCell(value),
    };

    private static JsonElement FloatingCell(double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > (double)SqlCellFormatter.MaxSafeJsonInteger)
        {
            return TextCell(value);
        }
        var rounded = double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return JsonSerializer.SerializeToElement(rounded, InfrastructureJsonContext.Default.Double);
    }

    private static JsonElement DecimalCell(decimal value)
    {
        if (Math.Abs(value) > SqlCellFormatter.MaxSafeJsonInteger || SqlCellFormatter.SignificantDigits(value) > 15)
        {
            return TextCell(value);
        }
        return JsonSerializer.SerializeToElement(value, InfrastructureJsonContext.Default.Decimal);
    }

    private static JsonElement DateCell(object value) => value switch
    {
        DateOnly date => JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), InfrastructureJsonContext.Default.String),
        DateTime date => JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), InfrastructureJsonContext.Default.String),
        DateTimeOffset date => JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), InfrastructureJsonContext.Default.String),
        _ => TextCell(value),
    };

    private static JsonElement TextCell(object value, string? clickHouseType = null)
    {
        var text = value switch
        {
            string plain => plain,
            DateTime moment => moment.ToString(DateTimeFormat(clickHouseType), CultureInfo.InvariantCulture),
            DateTimeOffset moment => moment.DateTime.ToString(DateTimeFormat(clickHouseType), CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            Guid guid => guid.ToString("D"),
            bool flag => flag ? "true" : "false",
            byte[] bytes => Convert.ToBase64String(bytes),
            JsonNode node => node.ToJsonString(),
            JsonElement element => element.GetRawText(),
            ITuple tuple => Structured(Enumerable.Range(0, tuple.Length).Select(index => tuple[index]).ToArray()),
            IEnumerable structured => Structured(structured),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        };
        if (text.Length > MaxTextLength) { text = text[..MaxTextLength]; }
        return JsonSerializer.SerializeToElement(text, InfrastructureJsonContext.Default.String);
    }

    private static string DateTimeFormat(string? clickHouseType)
    {
        var core = clickHouseType is null ? string.Empty : ClickHouseTypeMap.Unwrap(clickHouseType);
        var scale = core.StartsWith("DateTime64(", StringComparison.Ordinal) && core.Length > 11 && char.IsAsciiDigit(core[11]) ? core[11] - '0' : 0;
        return scale == 0 ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm:ss." + new string('f', scale);
    }

    private static string Structured(IEnumerable value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) { WriteStructuredValue(writer, value); }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteStructuredValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null or DBNull: writer.WriteNullValue(); break;
            case string s: writer.WriteStringValue(s); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case byte v: writer.WriteNumberValue(v); break;
            case sbyte v: writer.WriteNumberValue(v); break;
            case short v: writer.WriteNumberValue(v); break;
            case ushort v: writer.WriteNumberValue(v); break;
            case int v: writer.WriteNumberValue(v); break;
            case uint v: writer.WriteNumberValue(v); break;
            case long v: writer.WriteNumberValue(v); break;
            case ulong v: writer.WriteNumberValue(v); break;
            case float v: WriteFloat(writer, v); break;
            case double v: WriteDouble(writer, v); break;
            case decimal v: writer.WriteNumberValue(v); break;
            case Guid g: writer.WriteStringValue(g); break;
            case DateTime dt: writer.WriteStringValue(dt); break;
            case DateTimeOffset dto: writer.WriteStringValue(dto); break;
            case DateOnly d: writer.WriteStringValue(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); break;
            case TimeOnly t: writer.WriteStringValue(t.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)); break;
            case byte[] bytes: writer.WriteBase64StringValue(bytes); break;
            case JsonElement elem: elem.WriteTo(writer); break;
            case JsonNode node: node.WriteTo(writer); break;
            default: WriteCompositeOrFallback(writer, value); break;
        }
    }

    private static void WriteFloat(Utf8JsonWriter writer, float v)
    {
        if (float.IsFinite(v)) { writer.WriteNumberValue(v); } else { writer.WriteStringValue(v.ToString(CultureInfo.InvariantCulture)); }
    }

    private static void WriteDouble(Utf8JsonWriter writer, double v)
    {
        if (double.IsFinite(v)) { writer.WriteNumberValue(v); } else { writer.WriteStringValue(v.ToString(CultureInfo.InvariantCulture)); }
    }

    private static void WriteCompositeOrFallback(Utf8JsonWriter writer, object value)
    {
        switch (value)
        {
            case IDictionary dict: WriteDictionary(writer, dict); break;
            case ITuple tuple: WriteTuple(writer, tuple); break;
            case IEnumerable seq when TryWriteGenericKeyValueDictionary(writer, seq): break;
            case IEnumerable seq: WriteSequence(writer, seq); break;
            case IFormattable formattable: writer.WriteStringValue(formattable.ToString(null, CultureInfo.InvariantCulture)); break;
            default: writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty); break;
        }
    }

    private static void WriteDictionary(Utf8JsonWriter writer, IDictionary dict)
    {
        writer.WriteStartObject();
        foreach (DictionaryEntry entry in dict)
        {
            writer.WritePropertyName(Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty);
            WriteStructuredValue(writer, entry.Value);
        }
        writer.WriteEndObject();
    }

    private static void WriteTuple(Utf8JsonWriter writer, ITuple tuple)
    {
        writer.WriteStartArray();
        for (var i = 0; i < tuple.Length; i++) { WriteStructuredValue(writer, tuple[i]); }
        writer.WriteEndArray();
    }

    private static void WriteSequence(Utf8JsonWriter writer, IEnumerable seq)
    {
        writer.WriteStartArray();
        foreach (var item in seq) { WriteStructuredValue(writer, item); }
        writer.WriteEndArray();
    }

    private static bool TryWriteGenericKeyValueDictionary(Utf8JsonWriter writer, IEnumerable seq)
    {
        if (seq is IEnumerable<KeyValuePair<string, object?>> kvObj)
        {
            writer.WriteStartObject();
            foreach (var (k, v) in kvObj) { writer.WritePropertyName(k); WriteStructuredValue(writer, v); }
            writer.WriteEndObject();
            return true;
        }
        if (seq is IEnumerable<KeyValuePair<string, string>> kvStr)
        {
            writer.WriteStartObject();
            foreach (var (k, v) in kvStr) { writer.WriteString(k, v); }
            writer.WriteEndObject();
            return true;
        }
        return false;
    }
}
