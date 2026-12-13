using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// One short-lived JSON-RPC session to a running Flutter app's VM service. Every call is real:
/// <c>getVM</c>, then the inspector extension or <c>ext.flutter.reassemble</c>. A missing endpoint is
/// refused with the exact configuration key the operator must set.
/// </summary>
internal sealed class FlutterVmClient : IAsyncDisposable
{
    internal const string SettingKey = "IntoChatOS:Modules:flutter:Options:VmServiceUri";
    internal const string SettingEnvironment = "IntoChatOS__Modules__flutter__Options__VmServiceUri";

    private readonly ClientWebSocket _socket = new();
    private int _nextId;

    private FlutterVmClient(Uri endpoint) => Endpoint = endpoint;

    public Uri Endpoint { get; }

    public static Uri ResolveEndpoint(string? configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"Flutter VM service is not configured. Set {SettingKey} (environment {SettingEnvironment}) to the running app's ws:// or http:// URI.");
        }

        if (!Uri.TryCreate(configured.Trim(), UriKind.Absolute, out var parsed))
        {
            throw new InvalidOperationException(
                $"{SettingKey} must be an absolute ws://, wss://, http:// or https:// URI, but was '{configured}'.");
        }

        var builder = new UriBuilder(parsed)
        {
            Scheme = parsed.Scheme.ToLowerInvariant() switch
            {
                "ws" => "ws",
                "wss" => "wss",
                "http" => "ws",
                "https" => "wss",
                var scheme => throw new InvalidOperationException($"{SettingKey} must use ws, wss, http or https, but used '{scheme}'."),
            },
        };
        var path = builder.Path;
        if (string.IsNullOrEmpty(path) || path == "/")
        {
            builder.Path = "/ws";
        }
        else if (!path.EndsWith("/ws", StringComparison.OrdinalIgnoreCase))
        {
            builder.Path = path.EndsWith('/') ? path + "ws" : path + "/ws";
        }

        return builder.Uri;
    }

    public static async Task<FlutterVmClient> ConnectAsync(string? configured, CancellationToken cancellationToken)
    {
        var endpoint = ResolveEndpoint(configured);
        var client = new FlutterVmClient(endpoint);
        try
        {
            client._socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            await client._socket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException(
                $"Flutter app is not running or its VM service at {endpoint} is unreachable. Set {SettingKey} to the running app's URI.", error);
        }
    }

    public async Task<JsonElement> GetVmAsync(CancellationToken cancellationToken)
        => await CallAsync("getVM", null, cancellationToken).ConfigureAwait(false);

    public async Task<string> MainIsolateIdAsync(CancellationToken cancellationToken)
    {
        var vm = await GetVmAsync(cancellationToken).ConfigureAwait(false);
        if (!vm.TryGetProperty("isolates", out var isolates) || isolates.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("Flutter VM reported no isolates.");
        }

        foreach (var isolate in isolates.EnumerateArray())
        {
            if (isolate.TryGetProperty("isSystemIsolate", out var system) && system.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            if (isolate.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("Flutter VM reported no application isolate.");
    }

    public async Task<string> WidgetTreeJsonAsync(bool summaryOnly, CancellationToken cancellationToken)
    {
        var isolateId = await MainIsolateIdAsync(cancellationToken).ConfigureAwait(false);
        var method = summaryOnly
            ? "ext.flutter.inspector.getRootWidgetSummaryTree"
            : "ext.flutter.inspector.getRootWidget";
        var result = await CallAsync(
            method,
            new IntoChat.OS.Modules.Apps.FlutterJsonRpcParamsWire(isolateId, "intochat"),
            cancellationToken).ConfigureAwait(false);
        return result.GetRawText();
    }

    public async Task<IReadOnlyList<string>> RuntimeErrorsAsync(CancellationToken cancellationToken)
    {
        var vm = await GetVmAsync(cancellationToken).ConfigureAwait(false);
        var errors = new List<string>();
        if (vm.TryGetProperty("error", out var vmError))
        {
            errors.Add(vmError.GetRawText());
        }

        if (!vm.TryGetProperty("isolates", out var isolates) || isolates.ValueKind != JsonValueKind.Array)
        {
            return errors;
        }

        foreach (var isolate in isolates.EnumerateArray())
        {
            if (isolate.TryGetProperty("isSystemIsolate", out var system) && system.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            if (isolate.TryGetProperty("error", out var isolateError))
            {
                errors.Add(isolateError.GetRawText());
            }

            if (isolate.TryGetProperty("pauseEvent", out var pause)
                && pause.TryGetProperty("kind", out var kind)
                && kind.GetString() is { } pauseKind
                && (pauseKind.Contains("Exception", StringComparison.Ordinal) || pauseKind.Contains("Breakpoint", StringComparison.Ordinal)))
            {
                var message = pause.TryGetProperty("message", out var text) ? text.ToString() : pauseKind;
                errors.Add(message);
            }
        }

        return errors;
    }

    public async Task ReassembleAsync(CancellationToken cancellationToken)
    {
        var isolateId = await MainIsolateIdAsync(cancellationToken).ConfigureAwait(false);
        await CallAsync("ext.flutter.reassemble", new IntoChat.OS.Modules.Apps.FlutterJsonRpcParamsWire(isolateId), cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonElement> CallAsync(string method, IntoChat.OS.Modules.Apps.FlutterJsonRpcParamsWire? parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId).ToString();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new IntoChat.OS.Modules.Apps.FlutterJsonRpcWire("2.0", id, method, parameters),
            IntoChat.OS.Modules.Apps.WorkspacePascalJsonContext.Default.FlutterJsonRpcWire);
        await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);

        while (true)
        {
            using var document = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (!root.TryGetProperty("id", out var replyId) || !string.Equals(replyId.ToString(), id, StringComparison.Ordinal))
            {
                continue;
            }

            if (root.TryGetProperty("error", out var error))
            {
                throw new InvalidOperationException($"Flutter VM service {method} failed: {error}");
            }

            return root.TryGetProperty("result", out var result) ? result.Clone() : default;
        }
    }

    private async Task<JsonDocument> ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var stream = new MemoryStream();
        ValueWebSocketReceiveResult received;
        do
        {
            received = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("Flutter VM service closed the connection.");
            }

            stream.Write(buffer, 0, received.Count);
        }
        while (!received.EndOfMessage);

        stream.Position = 0;
        return await ParseFrameAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<JsonDocument> ParseFrameAsync(Stream stream, CancellationToken cancellationToken)
        => JsonDocument.ParseAsync(
            stream,
            new JsonDocumentOptions { MaxDepth = 512 },
            cancellationToken: cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
            }
            catch (WebSocketException)
            {
                _socket.Abort();
            }
        }

        _socket.Dispose();
    }
}
