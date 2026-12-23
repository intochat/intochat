using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace IntoChat.Tests.Unit.Invocation;

internal sealed class LoopbackBrainRelayServer : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly ConcurrentDictionary<string, Channel<string>> _inboxes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> _replies = new(StringComparer.Ordinal);

    public Uri BaseUri { get; }
    public ConcurrentQueue<string> CapturedBodies { get; } = new();

    private LoopbackBrainRelayServer(int port)
    {
        BaseUri = new Uri($"http://127.0.0.1:{port}/");
        _listener = new HttpListener();
        _listener.Prefixes.Add(BaseUri.AbsoluteUri);
        _listener.Start();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public static LoopbackBrainRelayServer Start()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return new LoopbackBrainRelayServer(port);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => HandleRequestAsync(context, ct), ct);
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken ct)
    {
        try
        {
            await DispatchAsync(context.Request, context.Response, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            _ = ex;
        }
        catch (Exception ex) when (ex is IOException or HttpListenerException or InvalidOperationException or ObjectDisposedException or System.Text.Json.JsonException)
        {
            _ = ex;
            TryCloseWithError(context.Response);
        }
    }

    private async Task DispatchAsync(HttpListenerRequest req, HttpListenerResponse res, CancellationToken ct)
    {
        var path = req.Url?.AbsolutePath ?? string.Empty;
        if (req.HttpMethod == "POST" && path == "/circle/v1/brains/send")
        {
            await HandleSendAsync(req, res, ct).ConfigureAwait(false);
        }
        else if (req.HttpMethod == "GET" && path == "/circle/v1/brains/next")
        {
            await HandleNextAsync(req, res, ct).ConfigureAwait(false);
        }
        else if (req.HttpMethod == "POST" && path == "/circle/v1/brains/reply")
        {
            await HandlePostReplyAsync(req, res, ct).ConfigureAwait(false);
        }
        else if (req.HttpMethod == "GET" && path.StartsWith("/circle/v1/brains/reply/", StringComparison.Ordinal))
        {
            await HandleGetReplyAsync(path, res, ct).ConfigureAwait(false);
        }
        else
        {
            res.StatusCode = (int)HttpStatusCode.NotFound;
            res.Close();
        }
    }

    private async Task HandleSendAsync(HttpListenerRequest req, HttpListenerResponse res, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct).ConfigureAwait(false);
        CapturedBodies.Enqueue(body);
        using var doc = JsonDocument.Parse(body);
        var to = doc.RootElement.GetProperty("to").GetString()
            ?? throw new InvalidOperationException("Missing 'to' field.");
        var inbox = _inboxes.GetOrAdd(to, static _ => Channel.CreateUnbounded<string>());
        await inbox.Writer.WriteAsync(body, ct).ConfigureAwait(false);
        res.StatusCode = (int)HttpStatusCode.OK;
        res.Close();
    }

    private async Task HandleNextAsync(HttpListenerRequest req, HttpListenerResponse res, CancellationToken ct)
    {
        var brainId = req.Headers["X-Brain-Id"];
        if (string.IsNullOrEmpty(brainId))
        {
            res.StatusCode = (int)HttpStatusCode.Unauthorized;
            res.Close();
            return;
        }

        var inbox = _inboxes.GetOrAdd(brainId, static _ => Channel.CreateUnbounded<string>());
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(TimeSpan.FromMilliseconds(100));
        try
        {
            if (await inbox.Reader.WaitToReadAsync(waitCts.Token).ConfigureAwait(false)
                && inbox.Reader.TryRead(out var payload))
            {
                await WriteJsonAsync(res, payload, ct).ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            _ = ex;
        }

        res.StatusCode = (int)HttpStatusCode.NoContent;
        res.Close();
    }

    private async Task HandlePostReplyAsync(HttpListenerRequest req, HttpListenerResponse res, CancellationToken ct)
    {
        var body = await ReadBodyAsync(req, ct).ConfigureAwait(false);
        CapturedBodies.Enqueue(body);
        using var doc = JsonDocument.Parse(body);
        var replyTo = doc.RootElement.GetProperty("replyToMessageId").GetString()
            ?? throw new InvalidOperationException("Missing 'replyToMessageId' field.");
        var tcs = _replies.GetOrAdd(replyTo, static _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));
        tcs.TrySetResult(body);
        res.StatusCode = (int)HttpStatusCode.OK;
        res.Close();
    }

    private async Task HandleGetReplyAsync(string path, HttpListenerResponse res, CancellationToken ct)
    {
        var messageId = Uri.UnescapeDataString(path["/circle/v1/brains/reply/".Length..]);
        var tcs = _replies.GetOrAdd(messageId, static _ => new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously));
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitCts.CancelAfter(TimeSpan.FromMilliseconds(100));
        try
        {
            var replyJson = await tcs.Task.WaitAsync(waitCts.Token).ConfigureAwait(false);
            _replies.TryRemove(messageId, out _);
            await WriteJsonAsync(res, replyJson, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            res.StatusCode = (int)HttpStatusCode.NoContent;
            res.Close();
        }
    }

    private static void TryCloseWithError(HttpListenerResponse response)
    {
        try
        {
            response.StatusCode = (int)HttpStatusCode.InternalServerError;
            response.Close();
        }
        catch (HttpListenerException ex)
        {
            _ = ex;
        }
        catch (ObjectDisposedException ex)
        {
            _ = ex;
        }
    }

    private static async Task<string> ReadBodyAsync(HttpListenerRequest request, CancellationToken ct)
    {
        using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = (int)HttpStatusCode.OK;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
        response.Close();
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        _listener.Close();
        try
        {
            await _acceptLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _ = ex;
        }
        _cts.Dispose();
    }
}
