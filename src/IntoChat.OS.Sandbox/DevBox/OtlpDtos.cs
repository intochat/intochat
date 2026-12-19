using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed record OtlpTraceExportRequest(OtlpResourceSpans[]? ResourceSpans);

internal sealed record OtlpLogsExportRequest(OtlpResourceLogs[]? ResourceLogs);

internal sealed record OtlpResourceSpans(OtlpResource? Resource, OtlpScopeSpans[]? ScopeSpans);

internal sealed record OtlpResourceLogs(OtlpResource? Resource, OtlpScopeLogs[]? ScopeLogs);

internal sealed record OtlpResource(OtlpKeyValue[]? Attributes);

internal sealed record OtlpKeyValue(string? Key, OtlpAnyValue? Value);

internal sealed record OtlpAnyValue(
    string? StringValue,
    [property: JsonConverter(typeof(OtlpInt32Converter))] int? IntValue);

internal sealed record OtlpScopeSpans(OtlpSpan[]? Spans);

internal sealed record OtlpScopeLogs(OtlpLogRecord[]? LogRecords);

internal sealed record OtlpSpan(
    string? TraceId,
    string? SpanId,
    string? ParentSpanId,
    string? Name,
    string? Kind,
    long StartTimeUnixNano,
    long EndTimeUnixNano,
    OtlpSpanStatus? Status,
    OtlpKeyValue[]? Attributes);

internal sealed record OtlpSpanStatus(
    [property: JsonConverter(typeof(OtlpStatusCodeConverter))] string? Code,
    string? Message);

internal sealed record OtlpLogRecord(
    long TimeUnixNano,
    string? SeverityText,
    OtlpAnyValue? Body);

internal sealed class OtlpInt32Converter : JsonConverter<int?>
{
    public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n))
        {
            return n;
        }

        if (reader.TokenType == JsonTokenType.String && int.TryParse(reader.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
        {
            return s;
        }

        return null;
    }

    public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
    {
        if (value.HasValue)
        {
            writer.WriteNumberValue(value.Value);
        }
        else
        {
            writer.WriteNullValue();
        }
    }
}

internal sealed class OtlpStatusCodeConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt32(out var code) => code == 2 ? "STATUS_CODE_ERROR" : code.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
        => writer.WriteStringValue(value);
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(OtlpTraceExportRequest))]
[JsonSerializable(typeof(OtlpLogsExportRequest))]
internal sealed partial class OtlpJsonContext : JsonSerializerContext;
