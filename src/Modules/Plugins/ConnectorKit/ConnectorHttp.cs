using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Polly;
using Polly.Retry;

namespace IntoChat.OS.Modules.Plugins.ConnectorKit;

internal static class ConnectorHttp
{
    private static readonly ResiliencePipeline<HttpResponseMessage> TransientPipeline =
        new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromMilliseconds(250),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .HandleResult(static r => r.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError),
                DelayGenerator = static args => ValueTask.FromResult(GetRetryAfterDelay(args.Outcome.Result)),
            })
            .Build();

    public static HttpRequestMessage Request(
        HttpMethod method,
        Uri uri,
        HttpContent? content = null,
        string? bearer = null,
        string? accept = "application/json",
        Action<HttpRequestHeaders>? headers = null)
    {
        var request = new HttpRequestMessage(method, uri) { Content = content };
        if (bearer is not null) { request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer); }
        if (accept is not null) { request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept)); }
        headers?.Invoke(request.Headers);
        return request;
    }

    public static StringContent JsonBody<T>(T value, JsonTypeInfo<T> typeInfo)
        => new(JsonSerializer.Serialize(value, typeInfo), Encoding.UTF8, "application/json");

    public static void GitHubHeaders(HttpRequestHeaders headers)
    {
        headers.UserAgent.ParseAdd("IntoChatOS/1.0");
        headers.Accept.ParseAdd("application/vnd.github+json");
        headers.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
        => await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

    public static Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient client,
        Func<HttpRequestMessage> buildRequest,
        CancellationToken ct)
        => TransientPipeline.ExecuteAsync(
            async token =>
            {
                using var request = buildRequest();
                var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError)
                {
                    return response;
                }
                return response;
            },
            ct).AsTask();

    public static Task<T?> SendJsonAsync<T>(HttpClient client, HttpRequestMessage request, JsonTypeInfo<T> typeInfo, CancellationToken ct)
        => SendJsonAsync(client, request, typeInfo, static response => response.IsSuccessStatusCode, ct);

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

    public static async Task<IReadOnlyList<TItem>> PaginateJsonAsync<TPage, TItem>(
        HttpClient client,
        Uri firstUri,
        Func<Uri, HttpRequestMessage> buildRequest,
        JsonTypeInfo<TPage> pageTypeInfo,
        Func<TPage, IEnumerable<TItem>> selectItems,
        int maxPages,
        CancellationToken ct)
    {
        var collected = new List<TItem>();
        Uri? next = firstUri;
        for (var pageIndex = 0; pageIndex < maxPages && next is not null; pageIndex++)
        {
            using var response = await SendWithRetryAsync(client, () => buildRequest(next), ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await SafeBodyAsync(response, ct).ConfigureAwait(false);
                throw new ConnectorHttpException(response.StatusCode, body);
            }
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var page = await JsonSerializer.DeserializeAsync(stream, pageTypeInfo, ct).ConfigureAwait(false);
            if (page is not null) { collected.AddRange(selectItems(page)); }
            next = TryGetNextLink(response.Headers);
        }
        return collected;
    }

    public static Uri? TryGetNextLink(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("Link", out var values)) { return null; }
        foreach (var headerValue in values)
        {
            foreach (var part in headerValue.Split(','))
            {
                if (!part.Contains("rel=\"next\"", StringComparison.OrdinalIgnoreCase)) { continue; }
                var start = part.IndexOf('<');
                var end = start >= 0 ? part.IndexOf('>', start + 1) : -1;
                if (start >= 0 && end > start + 1
                    && Uri.TryCreate(part[(start + 1)..end].Trim(), UriKind.Absolute, out var nextUri))
                {
                    return nextUri;
                }
            }
        }
        return null;
    }

    public static async Task<string> ReadBodyAsync(HttpResponseMessage response, int maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new ConnectorHttpException($"The connector response exceeded {maxBytes} bytes.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var bytes = await ReadBytesAsync(stream, maxBytes, ct).ConfigureAwait(false)
            ?? throw new ConnectorHttpException($"The connector response exceeded {maxBytes} bytes.");
        return Encoding.UTF8.GetString(bytes);
    }

    public static async Task<byte[]?> ReadBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var chunk = new byte[8192];
        using var buffer = new MemoryStream();
        while (true)
        {
            var limit = (int)Math.Min(chunk.Length, maxBytes - buffer.Length + 1);
            var read = await stream.ReadAsync(chunk.AsMemory(0, limit), ct).AsTask().WaitAsync(ct).ConfigureAwait(false);
            if (read == 0) { return buffer.ToArray(); }
            if (buffer.Length + read > maxBytes) { return null; }
            buffer.Write(chunk, 0, read);
        }
    }

    private static TimeSpan? GetRetryAfterDelay(HttpResponseMessage? response)
    {
        var retryAfter = response?.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero && delta <= TimeSpan.FromSeconds(30))
        {
            return delta;
        }
        if (retryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero && wait <= TimeSpan.FromSeconds(30)) { return wait; }
        }
        return null;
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

internal sealed class ConnectorHttpException : HttpRequestException
{
    public ConnectorHttpException(string message) : base(message) { }

    public ConnectorHttpException(Exception inner) : base(inner.Message, inner) { }

    public ConnectorHttpException(HttpStatusCode status, string body)
        : base($"The connector answered HTTP {(int)status}.", inner: null, statusCode: status)
    {
        Body = body;
    }

    public string? Body { get; }

    public bool StatusIs(params HttpStatusCode[] statuses)
        => StatusCode is { } code && statuses.Contains(code);
}
