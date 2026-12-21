using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MimeKit;

namespace IntoChat.OS.Modules.Google.Gmail;

internal sealed class GoogleInvalidResponseException : Exception;

internal static class GoogleApiReader
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private const int MaxBodyBytes = 256 * 1024;

    public static async Task<JsonDocument> Read(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength > MaxResponseBytes) { throw new GoogleInvalidResponseException(); }
        await using var input = await content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var count = await input.ReadAsync(buffer, ct);
            if (count == 0) { break; }
            if (output.Length + count > MaxResponseBytes) { throw new GoogleInvalidResponseException(); }
            output.Write(buffer, 0, count);
        }

        var document = JsonDocument.Parse(output.ToArray(), new JsonDocumentOptions { MaxDepth = 64 });
        if (document.RootElement.ValueKind == JsonValueKind.Object) { return document; }
        document.Dispose();
        throw new GoogleInvalidResponseException();
    }

    public static string? Optional(JsonElement root, string name, int maximum = 1024)
    {
        if (root.ValueKind != JsonValueKind.Object) { throw new GoogleInvalidResponseException(); }
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) { return null; }
        if (value.ValueKind != JsonValueKind.String) { throw new GoogleInvalidResponseException(); }
        var text = value.GetString()!;
        return text.Length > maximum ? throw new GoogleInvalidResponseException() : text;
    }

    public static string Required(JsonElement root, string name, int maximum = 1024)
        => Optional(root, name, maximum) is { } value && !string.IsNullOrWhiteSpace(value) ? value : throw new GoogleInvalidResponseException();

    public static ulong ParseHistoryId(string id)
        => id.Length is > 0 and <= 20 && ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number : throw new GoogleInvalidResponseException();

    public static string HistoryId(JsonElement root)
    {
        var value = Required(root, "historyId", 20);
        ParseHistoryId(value);
        return value;
    }

    public static GoogleHistoryPage History(JsonElement root, ulong start, int take)
    {
        var id = HistoryId(root);
        if (ParseHistoryId(id) < start) { throw new GoogleInvalidResponseException(); }
        var records = Array(root, "history", take);
        var prior = start;
        foreach (var record in records)
        {
            var current = ParseHistoryId(Required(record, "id", 20));
            if (current < prior || current > ParseHistoryId(id)) { throw new GoogleInvalidResponseException(); }
            prior = current;
        }
        return new(id, Optional(root, "nextPageToken", 8192), records.Length);
    }

    public static GoogleWatch Watch(JsonElement root)
    {
        var expiry = Required(root, "expiration", 20);
        if (!long.TryParse(expiry, NumberStyles.None, CultureInfo.InvariantCulture, out var millis)) { throw new GoogleInvalidResponseException(); }
        try { return new(HistoryId(root), DateTimeOffset.FromUnixTimeMilliseconds(millis)); }
        catch (ArgumentOutOfRangeException) { throw new GoogleInvalidResponseException(); }
    }

    public static GoogleMessagePage MessagePage(JsonElement root, int take)
        => new([.. Array(root, "messages", take).Select(static value => new GoogleMessageReference(Required(value, "id"), Required(value, "threadId")))],
            Optional(root, "nextPageToken", 8192));

    public static GoogleMessageMetadata Metadata(JsonElement root)
    {
        var headers = root.TryGetProperty("payload", out var payload) ? Headers(payload) : [];
        var labels = Array(root, "labelIds", 256).Select(static value => value.ValueKind == JsonValueKind.String && value.GetString() is { Length: <= 1024 } label
            ? label : throw new GoogleInvalidResponseException()).ToArray();
        DateTimeOffset? received = null;
        if (Optional(root, "internalDate", 20) is { } date)
        {
            if (!long.TryParse(date, NumberStyles.None, CultureInfo.InvariantCulture, out var millis)) { throw new GoogleInvalidResponseException(); }
            try { received = DateTimeOffset.FromUnixTimeMilliseconds(millis); }
            catch (ArgumentOutOfRangeException) { throw new GoogleInvalidResponseException(); }
        }
        return new(Required(root, "id"), Required(root, "threadId"), labels, received,
            Header(headers, "Subject"), Header(headers, "From"), Header(headers, "To"), Header(headers, "Cc"), Optional(root, "snippet", 16384));
    }

    public static GoogleMessageContent Message(JsonElement root)
    {
        var metadata = Metadata(root);
        var state = new MessageParseState();
        if (root.TryGetProperty("payload", out var payload)) { VisitPart(payload, 0, state); }
        return new(metadata, [.. state.Bodies], state.Bytes, state.Truncated, state.Attachments, [.. state.Omissions]);
    }

    private static void VisitPart(JsonElement part, int depth, MessageParseState state)
    {
        var id = Optional(part, "partId") ?? "";
        var type = Optional(part, "mimeType", 256);
        if (depth > 16 || ++state.Visited > 256)
        {
            state.Omissions.Add(new(id, type, "traversal_limit"));
            state.Truncated = true;
            return;
        }

        var filename = Optional(part, "filename", 4096);
        if (!string.IsNullOrEmpty(filename) || type?.StartsWith("message/", StringComparison.OrdinalIgnoreCase) == true)
        {
            state.Attachments = true;
            var reason = part.TryGetProperty("body", out var attachmentBody) && Optional(attachmentBody, "attachmentId") is not null
                ? "attachment_data_not_fetched" : "unsupported_body_type";
            state.Omissions.Add(new(id, type, reason));
            return;
        }

        if (part.TryGetProperty("body", out var body) && !ReadPartBody(part, body, id, type, filename, state)) { return; }
        if (!part.TryGetProperty("parts", out var children)) { return; }
        if (children.ValueKind != JsonValueKind.Array) { throw new GoogleInvalidResponseException(); }
        foreach (var child in children.EnumerateArray())
        {
            if (state.Visited >= 256) { state.Omissions.Add(new(id, type, "traversal_limit")); state.Truncated = true; break; }
            VisitPart(child, depth + 1, state);
        }
    }

    private static bool ReadPartBody(JsonElement part, JsonElement body, string id, string? type, string? filename, MessageParseState state)
    {
        if (Optional(body, "attachmentId") is not null) { state.Attachments = true; state.Omissions.Add(new(id, type, "attachment_data_not_fetched")); return false; }
        var data = Optional(body, "data", MaxResponseBytes);
        if (data is null || (data.Length == 0 && type is not ("text/plain" or "text/html"))) { return true; }
        if (type is not ("text/plain" or "text/html") || !string.IsNullOrEmpty(filename)) { state.Attachments = true; state.Omissions.Add(new(id, type, "unsupported_body_type")); return true; }
        var decoded = DecodeBodyBase64Url(data);
        if (!TryDecodeText(part, decoded, out var text)) { state.Omissions.Add(new(id, type, "unsupported_body_type")); return false; }
        AppendBoundedBody(id, type, text, state);
        return true;
    }

    private static byte[] DecodeBodyBase64Url(string data)
    {
        var unpadded = data.TrimEnd('=');
        if (data.Length - unpadded.Length > 2 || unpadded.Any(static c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
        { throw new GoogleInvalidResponseException(); }
        try { return Base64Url.DecodeFromChars(unpadded); }
        catch (FormatException) { throw new GoogleInvalidResponseException(); }
    }

    private static bool TryDecodeText(JsonElement part, byte[] decoded, out string text)
    {
        var contentType = Header(Headers(part), "Content-Type");
        var charset = contentType is not null && ContentType.TryParse(contentType, out var parsed) ? parsed.Charset : null;
        try
        {
            var encoding = string.IsNullOrWhiteSpace(charset)
                ? new UTF8Encoding(false, true)
                : Encoding.GetEncoding(charset, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            text = encoding.GetString(decoded);
            return true;
        }
        catch (ArgumentException) { text = ""; return false; }
    }

    private static void AppendBoundedBody(string id, string type, string text, MessageParseState state)
    {
        var builder = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (state.Bytes + rune.Utf8SequenceLength > MaxBodyBytes)
            {
                state.Omissions.Add(new(id, type, "size_limit"));
                state.Truncated = true;
                break;
            }
            builder.Append(rune);
            state.Bytes += rune.Utf8SequenceLength;
        }
        state.Bodies.Add(new(type, builder.ToString()));
    }

    private static JsonElement[] Array(JsonElement root, string property, int maximum)
    {
        if (root.ValueKind != JsonValueKind.Object) { throw new GoogleInvalidResponseException(); }
        if (!root.TryGetProperty(property, out var value)) { return []; }
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > maximum) { throw new GoogleInvalidResponseException(); }
        return [.. value.EnumerateArray()];
    }

    private static KeyValuePair<string, string>[] Headers(JsonElement part)
        => [.. Array(part, "headers", 256).Select(static header => new KeyValuePair<string, string>(Required(header, "name", 256), Optional(header, "value", 16384) ?? ""))];

    private static string? Header(KeyValuePair<string, string>[] headers, string name)
        => headers.FirstOrDefault(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private sealed class MessageParseState
    {
        public List<GoogleBodyPart> Bodies { get; } = [];
        public List<GoogleBodyOmission> Omissions { get; } = [];
        public int Bytes { get; set; }
        public int Visited { get; set; }
        public bool Truncated { get; set; }
        public bool Attachments { get; set; }
    }
}
