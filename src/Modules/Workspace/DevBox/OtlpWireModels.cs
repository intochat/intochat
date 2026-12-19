using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Workspace.DevBox;

internal sealed record OtlpErrorWire([property: JsonPropertyName("error")] string Error);

internal sealed record OtlpAnyValueWire(
    [property: JsonPropertyName("stringValue")] string? StringValue = null,
    [property: JsonPropertyName("intValue")] JsonElement? IntValue = null)
{
    public int? AsInt32()
    {
        if (IntValue is not { } elem) { return null; }
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var code)) { return code; }
        if (elem.ValueKind == JsonValueKind.String && int.TryParse(elem.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) { return parsed; }
        return null;
    }
}

internal sealed record OtlpKeyValueWire(
    [property: JsonPropertyName("key")] string? Key,
    [property: JsonPropertyName("value")] OtlpAnyValueWire? Value);

internal sealed record OtlpResourceWire(
    [property: JsonPropertyName("attributes")] OtlpKeyValueWire[]? Attributes);

internal sealed record OtlpSpanStatusWire(
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("code")] JsonElement? Code)
{
    public string ResolveCode()
    {
        if (Code is not { } elem) { return "Unset"; }
        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt32(out var num))
        {
            return num == 2 ? "STATUS_CODE_ERROR" : num.ToString(CultureInfo.InvariantCulture);
        }
        return elem.ValueKind == JsonValueKind.String ? (elem.GetString() ?? "Unset") : "Unset";
    }
}

internal sealed record OtlpSpanWire(
    [property: JsonPropertyName("traceId")] string? TraceId,
    [property: JsonPropertyName("spanId")] string? SpanId,
    [property: JsonPropertyName("parentSpanId")] string? ParentSpanId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("kind")] JsonElement? Kind,
    [property: JsonPropertyName("startTimeUnixNano")] JsonElement? StartTimeUnixNano,
    [property: JsonPropertyName("endTimeUnixNano")] JsonElement? EndTimeUnixNano,
    [property: JsonPropertyName("status")] OtlpSpanStatusWire? Status,
    [property: JsonPropertyName("attributes")] OtlpKeyValueWire[]? Attributes);

internal sealed record OtlpScopeSpansWire([property: JsonPropertyName("spans")] OtlpSpanWire[]? Spans);

internal sealed record OtlpResourceSpansWire(
    [property: JsonPropertyName("resource")] OtlpResourceWire? Resource,
    [property: JsonPropertyName("scopeSpans")] OtlpScopeSpansWire[]? ScopeSpans);

internal sealed record OtlpTracesRequestWire(
    [property: JsonPropertyName("resourceSpans")] OtlpResourceSpansWire[]? ResourceSpans);

internal sealed record OtlpLogRecordWire(
    [property: JsonPropertyName("timeUnixNano")] JsonElement? TimeUnixNano,
    [property: JsonPropertyName("severityText")] string? SeverityText,
    [property: JsonPropertyName("body")] JsonElement? Body);

internal sealed record OtlpScopeLogsWire([property: JsonPropertyName("logRecords")] OtlpLogRecordWire[]? LogRecords);

internal sealed record OtlpResourceLogsWire(
    [property: JsonPropertyName("resource")] OtlpResourceWire? Resource,
    [property: JsonPropertyName("scopeLogs")] OtlpScopeLogsWire[]? ScopeLogs);

internal sealed record OtlpLogsRequestWire(
    [property: JsonPropertyName("resourceLogs")] OtlpResourceLogsWire[]? ResourceLogs);
