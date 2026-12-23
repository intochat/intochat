using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.Modules.Web.Search;

internal static class WebSearchHttp
{
    private const int DefaultMaxJsonBytes = 2 * 1024 * 1024;

    public static HttpRequestMessage Request(
        HttpMethod method,
        Uri endpoint,
        HttpContent? content = null,
        string? accept = null,
        string? bearer = null,
        Action<HttpRequestHeaders>? headers = null)
    {
        var request = new HttpRequestMessage(method, endpoint) { Content = content };
        if (!string.IsNullOrWhiteSpace(accept))
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        }

        if (!string.IsNullOrWhiteSpace(bearer))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        headers?.Invoke(request.Headers);
        return request;
    }

    public static HttpContent JsonBody<T>(T value, JsonTypeInfo<T> jsonType)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, jsonType);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    public static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
        => client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

    public static async Task<string> ReadBodyAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is { } len && len > maxBytes)
        {
            throw new HttpRequestException($"Response exceeded {maxBytes} bytes.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[Math.Min(16_384, maxBytes)];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
            {
                throw new HttpRequestException($"Response exceeded {maxBytes} bytes.");
            }
            ms.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    public static async Task<T?> SendJsonAsync<T>(HttpClient client, HttpRequestMessage request, JsonTypeInfo<T> jsonType, CancellationToken ct)
    {
        using var response = await SendAsync(client, request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await ReadBodyAsync(response, DefaultMaxJsonBytes, ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(body) ? default : JsonSerializer.Deserialize(body, jsonType);
    }
}
