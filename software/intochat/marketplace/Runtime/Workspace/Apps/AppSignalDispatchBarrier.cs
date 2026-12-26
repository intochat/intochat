using IntoChat.Sdk.Sandbox;
using System.Collections.Concurrent;
using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Sdk.Sandbox.Signals;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Apps;

internal static class AppSignalDispatchBarrier
{
    private static readonly ConcurrentDictionary<string, Task> PendingByAppKey = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, HashSet<string>> DeployedSignalsByAppKey = new(StringComparer.Ordinal);

    public static void RegisterDeployedSignals(string appKey, IEnumerable<string> signals)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            return;
        }

        var set = new HashSet<string>(
            signals.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        DeployedSignalsByAppKey[appKey] = set;
    }

    public static void ClearDeployedSignals(string appKey)
    {
        if (!string.IsNullOrWhiteSpace(appKey))
        {
            DeployedSignalsByAppKey.TryRemove(appKey, out _);
        }
    }

    public static bool IsSignalDeclared(string appKey, string signal)
        => !string.IsNullOrWhiteSpace(appKey)
           && !string.IsNullOrWhiteSpace(signal)
           && DeployedSignalsByAppKey.TryGetValue(appKey, out var signals)
           && signals.Contains(signal.Trim());

    public static Task DispatchLiveSignalAsync(
        ISandboxRuntimeBridge bridge,
        string brainId,
        string appName,
        string appKey,
        string signal,
        string args,
        string[] operations,
        string appRequestedPayloadJson,
        ILogger log)
    {
        var task = RunLiveDispatchAsync(
            bridge,
            brainId,
            appName,
            appKey,
            signal,
            args,
            operations,
            appRequestedPayloadJson,
            log);
        Track(appKey, task);
        return task;
    }

    private static async Task RunLiveDispatchAsync(
        ISandboxRuntimeBridge bridge,
        string brainId,
        string appName,
        string appKey,
        string signal,
        string args,
        string[] operations,
        string appRequestedPayloadJson,
        ILogger log)
    {
        try
        {
            var signalDispatch = await bridge.DispatchSignalAsync(
                brainId,
                appName,
                signal,
                args,
                CancellationToken.None).ConfigureAwait(false);
            if (signalDispatch.Handled)
            {
                if (!string.IsNullOrWhiteSpace(signalDispatch.Error))
                {
                    throw new InvalidOperationException(signalDispatch.Error);
                }

                return;
            }

            var rule = new OperationIsDeclared(signal, operations, appName);
            if (rule.Broken)
            {
                throw new RuleViolationException(new Rejected("Emit", [rule.Name], [rule.Message]));
            }

            var fallback = await bridge.DispatchSignalAsync(
                brainId,
                appName,
                "apps.app-requested",
                appRequestedPayloadJson,
                CancellationToken.None).ConfigureAwait(false);
            if (fallback.Handled && !string.IsNullOrWhiteSpace(fallback.Error))
            {
                throw new InvalidOperationException(fallback.Error);
            }
        }
        catch (KeyNotFoundException ex)
        {
            log.LogDebug(ex, "Sandbox app {App} is not currently deployed in worker; signal '{Signal}' skipped.", appKey, signal);
        }
    }

    public static void Track(string appKey, Task dispatchTask)
    {
        if (string.IsNullOrWhiteSpace(appKey))
        {
            return;
        }

        var tracked = dispatchTask;
        PendingByAppKey.AddOrUpdate(
            appKey,
            tracked,
            (_, existing) => existing.IsCompleted ? tracked : WaitBothAsync(existing, tracked));

        _ = tracked.ContinueWith(
            static (completed, state) =>
            {
                _ = completed.Exception;
                if (state is string key)
                {
                    PendingByAppKey.TryRemove(new KeyValuePair<string, Task>(key, completed));
                }
            },
            appKey,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public static async Task WaitPendingAsync(string appKey)
    {
        if (string.IsNullOrWhiteSpace(appKey) || !PendingByAppKey.TryGetValue(appKey, out var pending))
        {
            return;
        }

        await pending.ConfigureAwait(true);
    }

    private static async Task WaitBothAsync(Task first, Task second)
    {
        try
        {
            await first.ConfigureAwait(false);
        }
        finally
        {
            await second.ConfigureAwait(false);
        }
    }
}
