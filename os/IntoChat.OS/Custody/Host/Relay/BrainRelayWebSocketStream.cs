using IntoChat.Sdk.Identity.Relay;
using System.Diagnostics;
using System.Net.WebSockets;

namespace IntoChat.Invocation;

internal interface IBrainRelayStreamHooks
{
    ValueTask AuthorizeAsync(HttpRequestMessage request, CancellationToken ct);
    Task<bool> PollOnceAsync(BrainEnvelopeReceiver receiver, CancellationToken ct);
}

internal sealed class BrainRelayWebSocketStream(
    string basePrefix,
    IBrainRelayStreamHooks hooks,
    TimeProvider timeProvider,
    BrainRelayClientOptions options)
{
    private const string StreamPath = "/circle/v1/brains/stream";

    public async Task RunAsync(BrainEnvelopeReceiver receiver, CancellationToken ct)
    {
        var httpStreamUri = new Uri(basePrefix + StreamPath);
        var wsStreamUri = RelayBackoff.ToWebSocketUri(httpStreamUri);
        var failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                failures = await RunOneConnectionAttemptAsync(httpStreamUri, wsStreamUri, receiver, failures, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
    }

    private async Task<int> RunOneConnectionAttemptAsync(
        Uri httpStreamUri, Uri wsStreamUri, BrainEnvelopeReceiver receiver, int failures, CancellationToken ct)
    {
        var (socket, nextFailures, fallback) = await TryConnectAsync(httpStreamUri, wsStreamUri, failures, ct).ConfigureAwait(false);
        if (fallback)
        {
            await RunHttpFallbackWindowAsync(receiver, ct).ConfigureAwait(false);
            return nextFailures;
        }
        if (socket is null) { return nextFailures; }

        try
        {
            WebSocketCloseStatus? closeStatus;
            using (socket)
            {
                closeStatus = await BrainRelaySessionLoop.ProcessAsync(
                    socket, httpStreamUri, receiver, options, timeProvider, () => failures = 0, ReportDiagnostic, ct).ConfigureAwait(false);
            }
            if (ct.IsCancellationRequested) { return failures; }
            return await HandleSocketCloseAsync(closeStatus, failures, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            return await TraceAndBackoffAsync(failures, $"WebSocket session ended with error ({error.GetType().Name}); backing off (attempt {{0}}).", ct).ConfigureAwait(false);
        }
    }

    private async Task<(WebSocket? Socket, int Failures, bool UseHttpFallback)> TryConnectAsync(
        Uri httpStreamUri, Uri wsStreamUri, int failures, CancellationToken ct)
    {
        try
        {
            return (await ConnectWebSocketAsync(httpStreamUri, wsStreamUri, ct).ConfigureAwait(false), failures, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (RelayBackoff.IsWebSocketAuthFailure(error))
        {
            failures = await TraceAndBackoffAsync(failures, $"WebSocket handshake authentication failed ({error.GetType().Name}); forcing token refresh and backing off (attempt {{0}}).", ct).ConfigureAwait(false);
            await TryRefreshAuthAsync(httpStreamUri, ct).ConfigureAwait(false);
            return (null, failures, false);
        }
        catch (Exception error) when (RelayBackoff.IsWebSocketUpgradeRejected(error))
        {
            ReportDiagnostic($"WebSocket upgrade unavailable ({error.GetType().Name}); falling back to HTTP polling.");
            return (null, failures, true);
        }
        catch (Exception error)
        {
            failures = await TraceAndBackoffAsync(failures, $"WebSocket connect failed ({error.GetType().Name}); backing off (attempt {{0}}).", ct).ConfigureAwait(false);
            return (null, failures, false);
        }
    }

    private async Task TryRefreshAuthAsync(Uri httpStreamUri, CancellationToken ct)
    {
        if (options.RefreshAuthOnHandshakeFailureAsync is null) { return; }
        try
        {
            await options.RefreshAuthOnHandshakeFailureAsync(httpStreamUri, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception refreshError)
        {
            ReportDiagnostic($"Forced auth refresh after WebSocket 401/403 failed ({refreshError.GetType().Name}).");
        }
    }

    private async Task<int> HandleSocketCloseAsync(WebSocketCloseStatus? closeStatus, int failures, CancellationToken ct)
    {
        var next = closeStatus is WebSocketCloseStatus.PolicyViolation or WebSocketCloseStatus.MessageTooBig ? failures + 1 : 1;
        var label = closeStatus is WebSocketCloseStatus.PolicyViolation ? $"1008 PolicyViolation; backing off (attempt {next})"
            : closeStatus is WebSocketCloseStatus.MessageTooBig ? $"1009 MessageTooBig; backing off (attempt {next})"
            : $"({closeStatus?.ToString() ?? "abrupt"}); reconnecting after backoff";
        options.OnStreamDiagnostic?.Invoke($"WebSocket closed {label}.");
        await RelayBackoff.DelayAsync(options, timeProvider, next, ct).ConfigureAwait(false);
        return next;
    }

    private async Task<int> TraceAndBackoffAsync(int failures, string format, CancellationToken ct)
    {
        var next = failures + 1;
        ReportDiagnostic(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, next));
        await RelayBackoff.DelayAsync(options, timeProvider, next, ct).ConfigureAwait(false);
        return next;
    }

    private void ReportDiagnostic(string message)
    {
        Trace.TraceWarning(message);
        options.OnStreamDiagnostic?.Invoke(message);
    }

    private async Task<WebSocket> ConnectWebSocketAsync(Uri httpStreamUri, Uri wsStreamUri, CancellationToken ct)
    {
        var headers = await BuildWebSocketHeadersAsync(httpStreamUri, ct).ConfigureAwait(false);
        if (options.WebSocketConnectAsync is not null)
        {
            return await options.WebSocketConnectAsync(wsStreamUri, headers, ct).ConfigureAwait(false);
        }
        return await ConnectClientWebSocketAsync(wsStreamUri, headers, ct).ConfigureAwait(false);
    }

    private async Task<Dictionary<string, string>> BuildWebSocketHeadersAsync(Uri httpStreamUri, CancellationToken ct)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (options.AuthorizeWebSocketAsync is not null)
        {
            await options.AuthorizeWebSocketAsync(httpStreamUri, headers, ct).ConfigureAwait(false);
            return headers;
        }
        using var probe = new HttpRequestMessage(HttpMethod.Get, httpStreamUri);
        await hooks.AuthorizeAsync(probe, ct).ConfigureAwait(false);
        if (probe.Headers.Authorization is not null) { headers["Authorization"] = probe.Headers.Authorization.ToString(); }
        foreach (var header in probe.Headers)
        {
            if (!string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                headers[header.Key] = string.Join(", ", header.Value);
            }
        }
        return headers;
    }

    private async Task<ClientWebSocket> ConnectClientWebSocketAsync(Uri wsStreamUri, Dictionary<string, string> headers, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        try
        {
            ws.Options.CollectHttpResponseDetails = true;
            ws.Options.KeepAliveInterval = options.KeepAliveInterval > TimeSpan.Zero ? options.KeepAliveInterval : TimeSpan.FromSeconds(25);
            foreach (var (name, value) in headers) { ws.Options.SetRequestHeader(name, value); }
            await ws.ConnectAsync(wsStreamUri, ct).ConfigureAwait(false);
            return ws;
        }
        catch (WebSocketException wsEx) when (ws.HttpStatusCode != 0 && wsEx.InnerException is not HttpRequestException { StatusCode: not null })
        {
            var code = ws.HttpStatusCode;
            ws.Dispose();
            throw new HttpRequestException($"WebSocket handshake failed with HTTP {(int)code} ({code}).", wsEx, code);
        }
        catch
        {
            ws.Dispose();
            throw;
        }
    }

    private async Task RunHttpFallbackWindowAsync(BrainEnvelopeReceiver receiver, CancellationToken ct)
    {
        var duration = options.HttpFallbackDuration > TimeSpan.Zero ? options.HttpFallbackDuration : TimeSpan.FromSeconds(30);
        var deadline = timeProvider.GetUtcNow() + duration;
        var errors = 0;
        while (!ct.IsCancellationRequested && timeProvider.GetUtcNow() < deadline)
        {
            try
            {
                var delivered = await hooks.PollOnceAsync(receiver, ct).ConfigureAwait(false);
                errors = 0;
                if (!delivered && timeProvider.GetUtcNow() < deadline)
                {
                    var remaining = deadline - timeProvider.GetUtcNow();
                    var pause = remaining < options.InitialReconnectDelay ? remaining : options.InitialReconnectDelay;
                    if (pause > TimeSpan.Zero) { await Task.Delay(pause, timeProvider, ct).ConfigureAwait(false); }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                errors = await TraceAndBackoffAsync(errors, $"HTTP fallback poll failed ({error.GetType().Name}); backing off (attempt {{0}}).", ct).ConfigureAwait(false);
            }
        }
    }
}
