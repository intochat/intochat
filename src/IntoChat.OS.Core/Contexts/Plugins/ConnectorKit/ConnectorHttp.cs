using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Modules.Plugins.ConnectorKit;

// The one JSON-over-HTTP shape for simple connector calls: authorized request, typed decode, and an error that keeps the
// HTTP status and body for the connector's own mapping. A refused status raises HttpRequestException (the same type a raw
// EnsureSuccessStatusCode call raised) with the response body carried in ConnectorHttpException when a caller needs it.
// It is internal transport mechanics only; custom auth (GitHub App token, Linear webhook, Salesforce MCP, Playwright
// sessions, Muncly embed, MCP sessions) keeps its own thin adapter and uses these helpers where they fit.
internal static class ConnectorHttp
{
    public static HttpRequestMessage Request(
        HttpMethod method,
        Uri uri,
        HttpContent? content = null,
        string? bearer = null,
        string? accept = "application/json",
        Action<HttpRequestHeaders>? headers = null)
    {
        var request = new HttpRequestMessage(method, uri) { Content = content };
        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (accept is not null)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        }

        headers?.Invoke(request.Headers);
        return request;
    }

    public static StringContent JsonBody<T>(T value, JsonTypeInfo<T> typeInfo)
        => new(JsonSerializer.Serialize(value, typeInfo), Encoding.UTF8, "application/json");

    // The three headers GitHub's REST API asks for on every connector call (user agent, media type, API version).
    public static void GitHubHeaders(HttpRequestHeaders headers)
    {
        headers.UserAgent.ParseAdd("IntoChatOS/1.0");
        headers.Accept.ParseAdd("application/vnd.github+json");
        headers.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
        => await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

    public static async Task<T?> SendJsonAsync<T>(
        HttpClient client,
        HttpRequestMessage request,
        JsonTypeInfo<T> typeInfo,
        CancellationToken ct)
        => await SendJsonAsync(client, request, typeInfo, static response => response.IsSuccessStatusCode, ct).ConfigureAwait(false);

    public static async Task<T?> SendJsonAsync<T>(
        HttpClient client,
        HttpRequestMessage request,
        JsonTypeInfo<T> typeInfo,
        Func<HttpResponseMessage, bool> acceptStatus,
        CancellationToken ct)
    {
        using var response = await SendAsync(client, request, ct).ConfigureAwait(false);
        if (!acceptStatus(response))
        {
            var body = await SafeBodyAsync(response, ct).ConfigureAwait(false);
            throw new ConnectorHttpException(response.StatusCode, body);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync(stream, typeInfo, ct).ConfigureAwait(false);
    }

    // Reads a response body bounded to maxBytes; over budget is a typed failure, never an unbounded allocation.
    public static async Task<string> ReadBodyAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new ConnectorHttpException($"The connector response exceeded {maxBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maxBytes)
            {
                throw new ConnectorHttpException($"The connector response exceeded {maxBytes} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task<string> SafeBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return string.Empty;
        }
    }
}

// A connector refusal or transport-shape failure: the caller maps it to the plugin's typed fault. It derives from
// HttpRequestException so existing callers that caught the raw HttpClient failure keep working unchanged.
internal sealed class ConnectorHttpException : HttpRequestException
{
    public ConnectorHttpException(string message) : base(message) { }

    public ConnectorHttpException(Exception inner) : base(inner.Message, inner) { }

    public ConnectorHttpException(System.Net.HttpStatusCode status, string body)
        : base($"The connector answered HTTP {(int)status}.", inner: null, statusCode: status)
    {
        Body = body;
    }

    public string? Body { get; }

    public bool StatusIs(params System.Net.HttpStatusCode[] statuses)
        => StatusCode is { } code && statuses.Contains(code);
}
