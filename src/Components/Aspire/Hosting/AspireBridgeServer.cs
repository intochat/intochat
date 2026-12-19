using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Aspire.Hosting;

internal sealed record AspireBridgeEndpoint(string SocketPath);

internal sealed class AspireBridgeServer(
    AspireBridgeEndpoint endpoint,
    ResourceNotificationService notifications,
    ResourceCommandService commands,
    ResourceLoggerService loggers,
    AspireBridgeSecrets secrets,
    ILogger<AspireBridgeServer>? logger = null)
    : BackgroundService
{
    private readonly ConcurrentDictionary<string, BridgeSnapshot> _latest = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, Channel<BridgeSnapshot>> _subscribers = new();
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AspireBridgeServer>.Instance;
    private readonly AspireBridgeSecrets _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _secrets.Resolve();
        TryDeleteSocket(endpoint.SocketPath);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(endpoint.SocketPath));
        listener.Listen(backlog: 32);
        _logger.LogInformation("Aspire UDS bridge listening on {SocketPath}.", endpoint.SocketPath);

        var watcher = WatchNotificationsAsync(stoppingToken);
        try
        {
            await AcceptLoopAsync(listener, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            await ShutdownBridgeAsync(watcher).ConfigureAwait(false);
        }
    }

    private async Task AcceptLoopAsync(Socket listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket client;
            try { client = await listener.AcceptAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task ShutdownBridgeAsync(Task watcher)
    {
        foreach (var channel in _subscribers.Values)
        {
            _ = channel.Writer.TryComplete();
        }

        try { await watcher.ConfigureAwait(false); }
        catch (OperationCanceledException) { _logger.LogDebug("Aspire bridge notification watcher cancelled."); }
        TryDeleteSocket(endpoint.SocketPath);
    }

    private async Task WatchNotificationsAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var ev in notifications.WatchAsync(ct).ConfigureAwait(false))
            {
                var snapshot = AspireBridgeMapping.From(ev);
                _latest[snapshot.InstanceId] = snapshot;
                foreach (var subscriber in _subscribers.Values)
                {
                    _ = subscriber.Writer.TryWrite(snapshot);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _logger.LogDebug("Aspire notification watch stopped.");
        }
    }

    private async Task HandleClientAsync(Socket client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                await DispatchClientCallAsync(client, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { _logger.LogDebug("Aspire bridge client cancelled."); }
            catch (Exception error) when (error is IOException or SocketException or JsonException or InvalidOperationException or ObjectDisposedException)
            {
                _logger.LogDebug(error, "Aspire UDS bridge client session ended.");
            }
        }
    }

    private async Task DispatchClientCallAsync(Socket client, CancellationToken ct)
    {
        _secrets.Resolve();
        await using var stream = new NetworkStream(client, ownsSocket: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        var call = string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize(line, AspireBridgeJsonContext.Default.BridgeCall);
        if (call is null) { return; }

        switch (call.Op)
        {
            case "subscribe":
                await StreamSnapshotsAsync(writer, ct).ConfigureAwait(false);
                break;
            case "command":
                var reply = await RunCommandAsync(call.InstanceId ?? "", call.Command ?? "", ct).ConfigureAwait(false);
                await SendAsync(writer, reply, AspireBridgeJsonContext.Default.BridgeCommandReply, ct).ConfigureAwait(false);
                break;
            case "console":
                var lines = await ReadConsoleTailAsync(call.InstanceId ?? "", call.Tail, ct).ConfigureAwait(false);
                await SendAsync(writer, new BridgeConsoleReply(lines), AspireBridgeJsonContext.Default.BridgeConsoleReply, ct).ConfigureAwait(false);
                break;
        }
    }

    private async Task StreamSnapshotsAsync(StreamWriter writer, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<BridgeSnapshot>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        _subscribers[id] = channel;
        try
        {
            foreach (var snapshot in _latest.Values) { await SendAsync(writer, snapshot, AspireBridgeJsonContext.Default.BridgeSnapshot, ct).ConfigureAwait(false); }
            await foreach (var snapshot in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) { await SendAsync(writer, snapshot, AspireBridgeJsonContext.Default.BridgeSnapshot, ct).ConfigureAwait(false); }
        }
        finally
        {
            _ = _subscribers.TryRemove(id, out _);
            _ = channel.Writer.TryComplete();
        }
    }

    private Task SendAsync<T>(StreamWriter writer, T reply, JsonTypeInfo<T> typeInfo, CancellationToken ct)
        => writer.WriteLineAsync(_secrets.Mask(JsonSerializer.Serialize(reply, typeInfo)).AsMemory(), ct);

    private async Task<BridgeCommandReply> RunCommandAsync(string instanceId, string commandName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(instanceId) || string.IsNullOrWhiteSpace(commandName))
        {
            return new BridgeCommandReply(false, "InstanceId and Command are required.");
        }

        try
        {
            var result = await commands.ExecuteCommandAsync(instanceId, commandName, ct).ConfigureAwait(false);
            return result.Success ? new BridgeCommandReply(true) : AspireRedaction.Reply(new BridgeCommandReply(false, result.Message ?? "Command failed."));
        }
        catch (Exception error) when (error is InvalidOperationException or TimeoutException or IOException or SocketException or HttpRequestException or ArgumentException)
        {
            _logger.LogWarning(error, "Aspire bridge command '{Command}' failed for '{InstanceId}'.", commandName, instanceId);
            return AspireRedaction.Reply(new BridgeCommandReply(false, error.Message));
        }
    }

    private async Task<string[]> ReadConsoleTailAsync(string instanceId, int tail, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) { return []; }
        var count = Math.Clamp(tail <= 0 ? 50 : tail, 1, 500);
        var queue = new Queue<string>(count + 1);
        try
        {
            await foreach (var batch in loggers.GetAllAsync(instanceId).WithCancellation(ct).ConfigureAwait(false))
            {
                EnqueueLogBatch(queue, batch, count);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or SocketException)
        {
            _logger.LogWarning(error, "Aspire bridge failed reading console tail for '{InstanceId}'.", instanceId);
            return [];
        }

        return [.. queue];
    }

    private static void EnqueueLogBatch(Queue<string> queue, IEnumerable<LogLine> batch, int count)
    {
        foreach (var entry in batch)
        {
            queue.Enqueue(AspireRedaction.Text(entry.Content) ?? string.Empty);
            if (queue.Count > count) { _ = queue.Dequeue(); }
        }
    }

    private void TryDeleteSocket(string path)
    {
        try
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete Aspire UDS bridge socket file {SocketPath}.", path);
        }
    }
}
