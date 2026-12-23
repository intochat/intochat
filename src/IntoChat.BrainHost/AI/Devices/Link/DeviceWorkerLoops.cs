using IntoChat.Access;
using IntoChat.Host.Configuration;
using IntoChat.Host.Orleans;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Link;

internal sealed partial class DeviceWorker
{
    private async ValueTask HandleOuterRetryAsync(Exception error, TimeSpan delay, CancellationToken stoppingToken)
    {
        if (error is DeviceLinkRevokedException)
        {
            _logger.LogInformation(error, "Device worker stopping poll: cloud credential was revoked.");
            await _capabilities.ResetAsync(CancellationToken.None).ConfigureAwait(false);
            await PersistRevokedStatusBestEffortAsync().ConfigureAwait(false);
            await DelayOrWakeAsync(_wakeSignal, ErrorDelay, stoppingToken).ConfigureAwait(false);
            return;
        }

        _logger.LogWarning(error, "Device worker failed; retrying in {DelayMs:F0} ms.", delay.TotalMilliseconds);
        _capabilities.MarkModelsDirty();
    }

    private async ValueTask RunOuterIterationAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var secrets = await _credentials.Read(stoppingToken).ConfigureAwait(false);
            if (secrets is null)
            {
                await _capabilities.ResetAsync(stoppingToken).ConfigureAwait(false);
                await DelayOrWakeAsync(_wakeSignal, IdleDelay, stoppingToken).ConfigureAwait(false);
                continue;
            }

            await _capabilities.SyncMetadataAsync(secrets, stoppingToken).ConfigureAwait(false);
            if (await RunLinkedSessionAsync(stoppingToken).ConfigureAwait(false))
            {
                await _capabilities.ResetAsync(CancellationToken.None).ConfigureAwait(false);
                await PersistRevokedStatusBestEffortAsync().ConfigureAwait(false);
                await DelayOrWakeAsync(_wakeSignal, ErrorDelay, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<bool> RunLinkedSessionAsync(CancellationToken stoppingToken)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var revokedFlag = 0;

        void SignalRevoked(DeviceLinkRevokedException error, string lane)
        {
            if (Interlocked.Exchange(ref revokedFlag, 1) == 0)
            {
                _logger.LogInformation(error, "Device worker lane '{Lane}' detected credential revocation; stopping active lanes.", lane);
                sessionCts.Cancel();
            }
        }

        await Task.WhenAll(
            RunHeartbeatLoopAsync(sessionCts.Token, SignalRevoked, sessionCts.Cancel),
            RunTunnelLoopAsync(sessionCts.Token, SignalRevoked)).ConfigureAwait(false);
        return Volatile.Read(ref revokedFlag) != 0;
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken sessionCt, Action<DeviceLinkRevokedException, string> onRevoked, Action onUnlinked)
    {
        var failures = 0;
        while (!sessionCt.IsCancellationRequested)
        {
            var interval = TimeSpan.FromSeconds(Math.Clamp(_capabilities.CurrentComputeOptions().HeartbeatIntervalSeconds, 1, 300));
            await DelayOrWakeQuietlyAsync(_heartbeatWake, interval, sessionCt).ConfigureAwait(false);
            if (sessionCt.IsCancellationRequested) { break; }

            var delay = await StepHeartbeatAsync(failures, sessionCt, onRevoked, onUnlinked).ConfigureAwait(false);
            if (delay < TimeSpan.Zero) { break; }
            if (delay > TimeSpan.Zero)
            {
                failures++;
                await DelayOrWakeQuietlyAsync(_heartbeatWake, delay, sessionCt).ConfigureAwait(false);
            }
            else { failures = 0; }
        }
    }

    private async Task<TimeSpan> StepHeartbeatAsync(int failures, CancellationToken sessionCt, Action<DeviceLinkRevokedException, string> onRevoked, Action onUnlinked)
    {
        try
        {
            var secrets = await _credentials.Read(sessionCt).ConfigureAwait(false);
            if (secrets is null) { onUnlinked(); return TimeSpan.FromMilliseconds(-1); }
            await _capabilities.SyncMetadataAsync(secrets, sessionCt).ConfigureAwait(false);
            return TimeSpan.Zero;
        }
        catch (OperationCanceledException) when (sessionCt.IsCancellationRequested) { return TimeSpan.FromMilliseconds(-1); }
        catch (DeviceLinkRevokedException error) { onRevoked(error, "heartbeat"); return TimeSpan.FromMilliseconds(-1); }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            var backoff = ComputeBackoffDelay(failures + 1, _jitterProvider);
            _capabilities.MarkModelsDirty();
            _logger.LogWarning(error, "Device worker lane 'heartbeat' failed (attempt {Attempt}); backing off {DelayMs:F0} ms.", failures + 1, backoff.TotalMilliseconds);
            return backoff;
        }
    }

    private async Task RunTunnelLoopAsync(CancellationToken sessionCt, Action<DeviceLinkRevokedException, string> onRevoked)
    {
        var failures = 0;
        var inFlight = new HashSet<Task>();
        try
        {
            while (!sessionCt.IsCancellationRequested)
            {
                inFlight.RemoveWhere(static call => call.IsCompleted);
                if (inFlight.Count >= MaxConcurrentCalls) { await Task.WhenAny(inFlight).ConfigureAwait(false); continue; }

                var (keepGoing, delay) = await StepTunnelAsync(failures, inFlight, sessionCt, onRevoked).ConfigureAwait(false);
                if (!keepGoing) { break; }
                failures = delay > TimeSpan.Zero ? failures + 1 : 0;
                if (delay > TimeSpan.Zero) { await DelayQuietlyAsync(delay, sessionCt).ConfigureAwait(false); }
            }
        }
        finally { await Task.WhenAll(inFlight).ConfigureAwait(false); }
    }

    private async Task<(bool KeepGoing, TimeSpan Delay)> StepTunnelAsync(int failures, HashSet<Task> inFlight, CancellationToken sessionCt, Action<DeviceLinkRevokedException, string> onRevoked)
    {
        try
        {
            var call = await _cloud.PollTunnelAsync(sessionCt).ConfigureAwait(false);
            if (call is not null) { inFlight.Add(Task.Run(() => AnswerAsync(call, sessionCt, onRevoked), CancellationToken.None)); }
            return (true, TimeSpan.Zero);
        }
        catch (OperationCanceledException) when (sessionCt.IsCancellationRequested) { return (false, TimeSpan.Zero); }
        catch (DeviceLinkRevokedException error) { onRevoked(error, "tunnel"); return (false, TimeSpan.Zero); }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException)
        {
            var backoff = ComputeBackoffDelay(failures + 1, _jitterProvider);
            _logger.LogWarning(error, "Device worker tunnel poll failed (attempt {Attempt}); backing off {DelayMs:F0} ms.", failures + 1, backoff.TotalMilliseconds);
            return (true, backoff);
        }
    }

    private async Task AnswerAsync(RemoteSynapseCall call, CancellationToken sessionCt, Action<DeviceLinkRevokedException, string> onRevoked)
    {
        try { await _tunnel.ExecuteAsync(call, sessionCt).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (sessionCt.IsCancellationRequested) { _logger.LogDebug(ex, "Tunnel call {CallId} cancelled by session shutdown.", call.CallId); }
        catch (DeviceLinkRevokedException error) { onRevoked(error, call.Capability); }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or TimeoutException or System.Text.Json.JsonException) { _logger.LogWarning(error, "Device worker could not answer tunnel call {CallId} ({Capability}) with {ErrorType}.", call.CallId, call.Capability, error.GetType().Name); }
    }

    private void OnSandboxConsentChanged(bool _) => ReleaseSignal(_heartbeatWake);
    private void OnResourceConsentChanged() => ReleaseSignal(_heartbeatWake);
    private void OnEngineeringConsentChanged(bool _) => ReleaseSignal(_heartbeatWake);

    private void ReleaseSignal(SemaphoreSlim signal)
    {
        if (signal.CurrentCount != 0) { return; }
        try { signal.Release(); }
        catch (SemaphoreFullException ex) { _logger.LogDebug(ex, "DeviceWorker wake signal already queued."); }
    }

    private async Task DelayOrWakeAsync(SemaphoreSlim signal, TimeSpan delay, CancellationToken ct)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delayTask = Task.Delay(delay, _clock, delayCts.Token);
        var wakeTask = signal.WaitAsync(delayCts.Token);
        var completed = await Task.WhenAny(delayTask, wakeTask).ConfigureAwait(false);
        await delayCts.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(delayTask, wakeTask).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { _logger.LogDebug(ex, "Internal wake race cancelled."); }
        if (completed == wakeTask && ct.IsCancellationRequested) { ct.ThrowIfCancellationRequested(); }
    }

    private async Task DelayOrWakeQuietlyAsync(SemaphoreSlim signal, TimeSpan delay, CancellationToken ct)
    {
        try { await DelayOrWakeAsync(signal, delay, ct).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested) { _logger.LogDebug(ex, "DeviceWorker wake cancelled."); }
    }

    private async Task DelayQuietlyAsync(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, _clock, ct).ConfigureAwait(false); }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested) { _logger.LogDebug(ex, "DeviceWorker delay cancelled."); }
    }

    private async Task PersistRevokedStatusBestEffortAsync()
    {
        if (_services is null) { return; }
        try
        {
            var brainId = IntoChatOSNames.DefaultOwnerBrainId;
            var edge = _services.GetService<CallerAuthority>();
            using var scope = edge?.Enter(edge.Module(DevicesHosting.ManifestName, new BrainId(brainId)));
            var link = SiloNeurons.Get<IDeviceLink>(_services, IDeviceLink.Key(brainId));
            _ = await link.Status().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogDebug(error, "Could not persist revoked device link status immediately; status will reconcile on next check.");
        }
    }
}
