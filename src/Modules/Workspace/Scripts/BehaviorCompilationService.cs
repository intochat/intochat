using System.Net.Http;
using System.Reflection;
using System.Security.Authentication;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Scripting;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace IntoChat.OS.Modules.Apps.Scripts;

internal sealed partial class BehaviorCompilationService(
    IServiceProvider? services,
    IBehaviorScriptCompiler? compiler,
    ISandboxRuntimeBridge? sandboxBridge,
    IBehaviorSandboxExecutor? sandboxExecutor,
    ISimulatedScriptRunner? simulatedRunner,
    ILogger logger)
{
    private static readonly TimeSpan ArrivalWait = TimeSpan.FromSeconds(5);
    private const int ReadPageSize = 128;

    private readonly ResiliencePipeline<bool> _retryPipeline = new ResiliencePipelineBuilder<bool>()
        .AddRetry(new RetryStrategyOptions<bool>
        {
            MaxRetryAttempts = 2,
            Delay = TimeSpan.FromMilliseconds(250),
            BackoffType = DelayBackoffType.Linear,
            ShouldHandle = new PredicateBuilder<bool>()
                .HandleResult(static ok => !ok)
                .Handle<HttpRequestException>()
                .Handle<AuthenticationException>(),
        })
        .Build();

    public IBehaviorScriptCompiler ResolveCompiler()
        => compiler
            ?? ResolveService<IBehaviorScriptCompiler>()
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");

    public static bool VerifyApprovedDigest(string scriptId, string source, string approvedSha256, out string? error)
    {
        var actualSha = CanonicalSha256.Hex(source);
        if (!string.IsNullOrWhiteSpace(approvedSha256)
            && string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            error = null;
            return true;
        }
        error = $"Approval digest mismatch for '{scriptId}': expected '{approvedSha256}', actual '{actualSha}'.";
        return false;
    }

    public async Task<MountedBehaviorInstance> StartMountAsync(
        MountedBehaviorContext host,
        string scriptId,
        string source,
        BehaviorScriptCompilation compilation,
        Dictionary<string, PersistedBehaviorCursor> cursors,
        string? experienceId,
        DateTimeOffset mountedAt,
        long processedCount,
        string? ownerPrincipalId,
        string? ownerAccountId,
        CancellationToken ct)
    {
        var caller = BehaviorGrantCoordinator.CaptureScriptCaller(host.BrainId, host.Caller, ResolveService<EdgeAuthority>(), scriptId, ownerPrincipalId, ownerAccountId);
        var remoteExecutor = sandboxExecutor ?? sandboxBridge as IBehaviorSandboxExecutor ?? ResolveService<IBehaviorSandboxExecutor>();
        if (remoteExecutor is not null)
        {
            return await StartRemoteMountAsync(host, remoteExecutor, scriptId, source, compilation, cursors, experienceId, mountedAt, processedCount, ownerPrincipalId, ownerAccountId, ct).ConfigureAwait(false);
        }
        return await StartSimulatedMountAsync(host, caller, scriptId, source, compilation, cursors, experienceId, mountedAt, processedCount, ownerPrincipalId, ownerAccountId, ct).ConfigureAwait(false);
    }

    private async Task<MountedBehaviorInstance> StartRemoteMountAsync(
        MountedBehaviorContext host, IBehaviorSandboxExecutor remoteExecutor, string scriptId, string source,
        BehaviorScriptCompilation compilation, Dictionary<string, PersistedBehaviorCursor> cursors, string? experienceId,
        DateTimeOffset mountedAt, long processedCount, string? ownerPrincipalId, string? ownerAccountId, CancellationToken ct)
    {
        var deploy = await remoteExecutor.DeployBehaviorAsync(
            host.BrainId, scriptId, compilation.Capabilities.Sha256, compilation.AssemblyBytes,
            compilation.Capabilities.ScopedContracts, compilation.Capabilities.SubscribedSignals, ct).ConfigureAwait(false);
        if (!deploy.Succeeded)
        {
            throw new InvalidOperationException(deploy.Error ?? $"Remote sandbox rejected behavior '{scriptId}'.");
        }
        var instance = new MountedBehaviorInstance(
            scriptId, source, compilation.Capabilities, cursors, experienceId, mountedAt,
            processedCount, ownerPrincipalId, ownerAccountId, isRemote: true, remoteExecutor);
        instance.StartLoop(loopCt => RunRemotePumpAsync(host, instance, remoteExecutor, loopCt));
        return instance;
    }

    private async Task<MountedBehaviorInstance> StartSimulatedMountAsync(
        MountedBehaviorContext host, Caller? caller, string scriptId, string source,
        BehaviorScriptCompilation compilation, Dictionary<string, PersistedBehaviorCursor> cursors, string? experienceId,
        DateTimeOffset mountedAt, long processedCount, string? ownerPrincipalId, string? ownerAccountId, CancellationToken ct)
    {
        var runner = simulatedRunner ?? ResolveService<ISimulatedScriptRunner>()
            ?? throw new InvalidOperationException($"Behavior execution is unavailable for '{scriptId}': neither {nameof(IBehaviorSandboxExecutor)} nor {nameof(ISimulatedScriptRunner)} is registered.");
        var instance = new MountedBehaviorInstance(
            scriptId, source, compilation.Capabilities, cursors, experienceId, mountedAt,
            processedCount, ownerPrincipalId, ownerAccountId, isRemote: false, remoteExecutor: null);
        var scopedBrain = new MountedBehaviorBrain(host, instance, ResolveService<EdgeAuthority>(), caller);
        var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scopedBrain.SetReadySignal(readyTcs);
        instance.Status = BehaviorMountStatus.Running;
        using (scopedBrain.EnterCallerScope())
        {
            instance.SetScriptHandle(runner.StartScript(compilation.AssemblyBytes, scopedBrain, error =>
            {
                instance.LastError = error.Message;
                instance.Status = BehaviorMountStatus.Faulted;
                readyTcs.TrySetResult();
                LogMountedFault(logger, error, instance.ScriptId, host.BrainId.Value);
            }));
        }
        await WaitForReadyAsync(readyTcs, host.Clock, ct).ConfigureAwait(false);
        return instance;
    }

    private static async Task WaitForReadyAsync(TaskCompletionSource readyTcs, TimeProvider clock, CancellationToken ct)
    {
        using var readyTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(2), clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, readyTimeout.Token);
        try { await readyTcs.Task.WaitAsync(linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { readyTcs.TrySetCanceled(linked.Token); }
    }

    private async Task RunRemotePumpAsync(MountedBehaviorContext host, MountedBehaviorInstance instance, IBehaviorSandboxExecutor remoteExecutor, CancellationToken loopCt)
    {
        instance.Status = BehaviorMountStatus.Running;
        var aliases = instance.Capabilities.SubscribedSignals;
        if (aliases.Length == 0 || (host.SignalHistory is null && host.Held is null)) { return; }
        var streamKey = MountedBehaviorInstance.StreamKeyOf(aliases, null);
        var stream = new HeldStream(IScriptCursor.Subscriber(host.BrainId.Value, instance.ScriptId, null), aliases, null);
        var after = instance.GetCursor(streamKey);
        try
        {
            if (host.Held is not null) { await PumpHeldAsync(host, instance, remoteExecutor, stream, streamKey, aliases, after, loopCt).ConfigureAwait(false); }
            else if (host.SignalHistory is not null) { await PumpHistoryAsync(host, instance, remoteExecutor, streamKey, aliases, after, loopCt).ConfigureAwait(false); }
        }
        catch (OperationCanceledException ex) when (loopCt.IsCancellationRequested)
        { logger.LogDebug(ex, "Remote behavior pump cancelled for '{ScriptId}'.", instance.ScriptId); }
        catch (Exception error)
        {
            instance.LastError = error.Message;
            instance.Status = BehaviorMountStatus.Faulted;
            LogRemoteFault(logger, error, instance.ScriptId, host.BrainId.Value);
        }
    }

    private async Task PumpHeldAsync(
        MountedBehaviorContext host, MountedBehaviorInstance instance, IBehaviorSandboxExecutor remoteExecutor,
        HeldStream stream, string streamKey, string[] aliases, long after, CancellationToken loopCt)
    {
        while (!loopCt.IsCancellationRequested)
        {
            var page = await host.Held!.Read(stream, after, ReadPageSize, loopCt).ConfigureAwait(false);
            foreach (var sig in page.Signals)
            {
                var payloadJson = System.Text.Encoding.UTF8.GetString(sig.Json.Span);
                if (await DispatchWithRetryAsync(host.BrainId.Value, instance, remoteExecutor, sig.Alias, payloadJson, loopCt).ConfigureAwait(false))
                {
                    await host.AckStream(instance, streamKey, aliases, sig.Alias, null, sig.Position, loopCt).ConfigureAwait(false);
                }
            }
            after = page.Read;
            if (!page.More) { await host.Held.Arrival(stream, after, ArrivalWait, loopCt).ConfigureAwait(false); }
        }
    }

    private async Task PumpHistoryAsync(
        MountedBehaviorContext host, MountedBehaviorInstance instance, IBehaviorSandboxExecutor remoteExecutor,
        string streamKey, string[] aliases, long after, CancellationToken loopCt)
    {
        await foreach (var entry in host.SignalHistory!.Watch(after, loopCt).ConfigureAwait(false))
        {
            var alias = MountedBehaviorInstance.SignalAliasOf(entry.Signal);
            if (!aliases.Contains(alias, StringComparer.OrdinalIgnoreCase)) { after = Math.Max(after, entry.Sequence); continue; }
            var payloadJson = System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(entry.Signal, entry.Signal.GetType()));
            if (await DispatchWithRetryAsync(host.BrainId.Value, instance, remoteExecutor, alias, payloadJson, loopCt).ConfigureAwait(false))
            {
                await host.AckStream(instance, streamKey, aliases, alias, null, entry.Sequence, loopCt).ConfigureAwait(false);
            }
            after = Math.Max(after, entry.Sequence);
        }
    }

    private async Task<bool> DispatchWithRetryAsync(
        string brainId, MountedBehaviorInstance instance, IBehaviorSandboxExecutor remoteExecutor,
        string signalAlias, string payloadJson, CancellationToken loopCt)
    {
        try
        {
            var delivered = await _retryPipeline.ExecuteAsync(async token =>
            {
                var dispatch = await remoteExecutor.DispatchBehaviorSignalAsync(brainId, instance.ScriptId, signalAlias, payloadJson, token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(dispatch.Error)) { return true; }
                if (!IsTransientTransportError(dispatch.Error)) { throw new InvalidOperationException(dispatch.Error); }
                instance.LastError = dispatch.Error;
                return false;
            }, loopCt).ConfigureAwait(false);
            if (!delivered) { LogRemoteSignalSkipped(logger, instance.ScriptId, signalAlias, brainId, instance.LastError ?? string.Empty); }
            return delivered;
        }
        catch (Exception error) when (!loopCt.IsCancellationRequested && (IsTransientTransportError(error.Message) || error is HttpRequestException or AuthenticationException or TimeoutException or TaskCanceledException))
        {
            instance.LastError = error.Message;
            LogRemoteSignalException(logger, error, instance.ScriptId, signalAlias, brainId);
            return false;
        }
    }

    internal static bool IsTransientTransportError(string? error)
        => !string.IsNullOrWhiteSpace(error)
           && (error.Contains("SSL connection could not be established", StringComparison.OrdinalIgnoreCase)
               || error.Contains("AuthenticationException", StringComparison.OrdinalIgnoreCase)
               || error.Contains("remote certificate", StringComparison.OrdinalIgnoreCase)
               || error.Contains("HttpRequestException", StringComparison.OrdinalIgnoreCase)
               || error.Contains("HttpClient.Timeout", StringComparison.OrdinalIgnoreCase)
               || error.Contains("TaskCanceledException", StringComparison.OrdinalIgnoreCase)
               || error.Contains("TimeoutException", StringComparison.OrdinalIgnoreCase)
               || error.Contains("Connection refused", StringComparison.OrdinalIgnoreCase)
               || error.Contains("actively refused", StringComparison.OrdinalIgnoreCase));

    private TService? ResolveService<TService>() where TService : class
        => services?.GetService(typeof(TService)) as TService;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mounted behavior script '{ScriptId}' faulted on brain '{Brain}'.")]
    private static partial void LogMountedFault(ILogger logger, Exception error, string scriptId, string brain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote behavior pump '{ScriptId}' faulted on brain '{Brain}'.")]
    private static partial void LogRemoteFault(ILogger logger, Exception error, string scriptId, string brain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote behavior pump '{ScriptId}' skipped signal '{SignalAlias}' on brain '{Brain}': {Error}")]
    private static partial void LogRemoteSignalSkipped(ILogger logger, string scriptId, string signalAlias, string brain, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Remote behavior pump '{ScriptId}' skipped signal '{SignalAlias}' on brain '{Brain}' after transport errors.")]
    private static partial void LogRemoteSignalException(ILogger logger, Exception error, string scriptId, string signalAlias, string brain);
}
