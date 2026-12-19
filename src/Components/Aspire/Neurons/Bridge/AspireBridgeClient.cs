using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IntoChat.Aspire.Bridge;

internal sealed partial class AspireBridgeClient(
    AspireHostStore store,
    IConfiguration configuration,
    IServiceProvider services,
    ILogger<AspireBridgeClient> logger,
    TimeProvider? clock = null)
    : BackgroundService, IAspireRuntimeBridge
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(10);
    private readonly ILogger _logger = logger;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private string? SocketPath => configuration[AspireBridgeProtocol.SocketPathKey];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var path = SocketPath;
        if (string.IsNullOrWhiteSpace(path)) { return; }

        var backoff = TimeSpan.FromMilliseconds(250);
        while (!stoppingToken.IsCancellationRequested)
        {
            backoff = await RunReconnectAttemptAsync(path, backoff, stoppingToken).ConfigureAwait(false);
            store.SetConnected(false);
            if (!await DelayReconnectAsync(backoff, stoppingToken).ConfigureAwait(false)) { break; }
            backoff = TimeSpan.FromMilliseconds(Math.Min(backoff.TotalMilliseconds * 2, MaxBackoff.TotalMilliseconds));
        }

        store.SetConnected(false);
    }

    private async Task<TimeSpan> RunReconnectAttemptAsync(string path, TimeSpan backoff, CancellationToken stoppingToken)
    {
        try
        {
            await RunEventStreamAsync(path, stoppingToken).ConfigureAwait(false);
            return TimeSpan.FromMilliseconds(250);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return backoff;
        }
        catch (Exception error) when (error is SocketException or IOException or JsonException or InvalidOperationException or ObjectDisposedException)
        {
            store.SetConnected(false);
            _logger.LogDebug(error, "Aspire UDS bridge stream disconnected; reconnecting in {Delay}.", backoff);
            return backoff;
        }
    }

    private async Task<bool> DelayReconnectAsync(TimeSpan backoff, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(backoff, _clock, stoppingToken).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task RunEventStreamAsync(string path, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        var subscribe = JsonSerializer.Serialize(new BridgeCall("subscribe"), AspireBridgeJsonContext.Default.BridgeCall);
        await writer.WriteLineAsync(subscribe.AsMemory(), ct).ConfigureAwait(false);
        store.SetConnected(true);
        _logger.LogInformation("Connected to Aspire AppHost UDS bridge.");
        await ReadSnapshotStreamAsync(reader, ct).ConfigureAwait(false);
    }

    private async Task ReadSnapshotStreamAsync(StreamReader reader, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) { break; }
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            var snapshot = JsonSerializer.Deserialize(line, AspireBridgeJsonContext.Default.BridgeSnapshot);
            if (snapshot is null) { continue; }
            var changes = store.Apply(snapshot);
            if (changes.Count > 0) { await NotifyBrainsAsync([.. changes], ct).ConfigureAwait(false); }
        }
    }

    private async Task NotifyBrainsAsync(AspireResourceChanged[] changes, CancellationToken ct)
    {
        var proxies = services.GetService<INeuronProxies>();
        if (proxies is null) { return; }
        var edge = services.GetService<EdgeAuthority>();
        foreach (var brain in store.Brains)
        {
            try
            {
                using var scope = edge?.Enter(edge.Module(AspireModule.ManifestName, brain));
                await proxies.Get<IAspireFeed>(new NeuronId(brain, AspireModule.ManifestName, IAspire.KeyPattern)).Changed(changes).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception error) when (error is InvalidOperationException or TimeoutException or IOException or SocketException or UnauthorizedAccessException)
            {
                LogBrainNotifyFailed(_logger, error, brain.Value);
            }
        }
    }

    public async Task<BridgeCommandReply> ExecuteAsync(string instanceId, string command, TimeSpan timeout, CancellationToken ct)
    {
        var path = SocketPath;
        if (string.IsNullOrWhiteSpace(path) || !store.Connected) { return new BridgeCommandReply(false, "Aspire bridge is unavailable."); }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        try
        {
            var reply = await SendRequestAsync(path, new BridgeCall("command", InstanceId: instanceId, Command: command), AspireBridgeJsonContext.Default.BridgeCommandReply, linked.Token).ConfigureAwait(false);
            return reply ?? new BridgeCommandReply(false, "No reply from AppHost bridge.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new BridgeCommandReply(false, "Command timed out waiting for the AppHost."); }
        catch (Exception error) when (error is SocketException or IOException or JsonException or InvalidOperationException)
        {
            LogCommandFailed(_logger, error, command, instanceId);
            return new BridgeCommandReply(false, error.Message);
        }
    }

    public async Task<string[]> ConsoleLogAsync(string instanceId, int tail, TimeSpan timeout, CancellationToken ct)
    {
        var path = SocketPath;
        if (string.IsNullOrWhiteSpace(path) || !store.Connected) { return []; }
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        try
        {
            var reply = await SendRequestAsync(path, new BridgeCall("console", InstanceId: instanceId, Tail: Math.Clamp(tail, 1, 500)), AspireBridgeJsonContext.Default.BridgeConsoleReply, linked.Token).ConfigureAwait(false);
            return reply?.Lines ?? [];
        }
        catch (OperationCanceledException) { return []; }
        catch (Exception error) when (error is SocketException or IOException or JsonException or InvalidOperationException)
        {
            LogConsoleReadFailed(_logger, error, instanceId);
            return [];
        }
    }

    private static async Task<TReply?> SendRequestAsync<TReply>(string path, BridgeCall call, JsonTypeInfo<TReply> replyTypeInfo, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        await writer.WriteLineAsync(JsonSerializer.Serialize(call, AspireBridgeJsonContext.Default.BridgeCall).AsMemory(), ct).ConfigureAwait(false);
        var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(line) ? default : JsonSerializer.Deserialize(line, replyTypeInfo);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure notifying brain {Brain} of Aspire resource changes.")]
    private static partial void LogBrainNotifyFailed(ILogger logger, Exception error, string brain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure executing Aspire command '{Command}' on '{InstanceId}'.")]
    private static partial void LogCommandFailed(ILogger logger, Exception error, string command, string instanceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure reading Aspire console log for '{InstanceId}'.")]
    private static partial void LogConsoleReadFailed(ILogger logger, Exception error, string instanceId);
}
