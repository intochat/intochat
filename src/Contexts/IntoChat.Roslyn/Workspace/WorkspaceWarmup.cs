using System.Text.Json;
using DigitalBrain.Neurons;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

internal sealed partial class WorkspaceWarmup(
    IRoslynSandboxBridge bridge,
    IServiceProvider plain,
    IOptions<RoslynModuleOptions> options,
    ILogger<WorkspaceWarmup> logger,
    TimeProvider? clock = null) : IHostedService
{
    private readonly CancellationTokenSource _stopping = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var path = options.Value.SolutionPath;
        if (string.IsNullOrWhiteSpace(path)) { return Task.CompletedTask; }

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            LogInvalidSolutionPath(logger, error, path);
            return Task.CompletedTask;
        }

        _ = RecordOpenAsync(fullPath, options.Value.WorkspaceKey);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _stopping.Cancel();
        return Task.CompletedTask;
    }

    private async Task RecordOpenAsync(string fullPath, string key)
    {
        if (!await TryOpenSandboxAsync(fullPath).ConfigureAwait(false)) { return; }

        var neuron = plain.GetRequiredService<INeuronProxies>().Get<IRoslyn>(new DigitalBrain.NeuronId(new DigitalBrain.BrainId(RoslynNeuron.SystemBrain), RoslynNeuron.Type, key));
        for (var attempt = 0; attempt < 30; attempt++)
        {
            if (await TryRecordNeuronOpenAsync(neuron, fullPath, key, attempt).ConfigureAwait(false)) { return; }
            if (!await WaitRetryDelayAsync().ConfigureAwait(false)) { return; }
        }
    }

    private async Task<bool> TryOpenSandboxAsync(string fullPath)
    {
        try
        {
            var status = await bridge.CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceOpen,
                new RoslynWorkspaceOpenWireRequest(fullPath),
                RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                _stopping.Token).ConfigureAwait(false);
            return status.Phase == WorkspacePhase.Ready;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { return false; }
        catch (Exception error) when (error is HttpRequestException or TimeoutException or InvalidOperationException or IOException or JsonException)
        {
            LogWarmupOpenFailed(logger, error, fullPath);
            return false;
        }
    }

    private async Task<bool> TryRecordNeuronOpenAsync(IRoslyn neuron, string fullPath, string key, int attempt)
    {
        try
        {
            _ = await neuron.Open(new OpenWorkspace(fullPath)).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (error is HttpRequestException or TimeoutException or InvalidOperationException or IOException or JsonException)
        {
            if (attempt == 29) { LogRecordOpenGaveUp(logger, error, fullPath, key, attempt + 1); }
            else { LogRecordOpenRetrying(logger, error, fullPath, key); }
            return false;
        }
    }

    private async Task<bool> WaitRetryDelayAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(1), _clock, _stopping.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { return false; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The configured solution path '{SolutionPath}' is not a valid path; the workspace stays closed until it is opened by hand.")]
    private static partial void LogInvalidSolutionPath(ILogger logger, Exception error, string solutionPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening configured Roslyn solution '{SolutionPath}' failed during warmup.")]
    private static partial void LogWarmupOpenFailed(ILogger logger, Exception error, string solutionPath);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recording the open of {SolutionPath} on {Key} failed after {Attempts} attempts; giving up.")]
    private static partial void LogRecordOpenGaveUp(ILogger logger, Exception error, string solutionPath, string key, int attempts);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Recording the open of {SolutionPath} on {Key} failed; retrying.")]
    private static partial void LogRecordOpenRetrying(ILogger logger, Exception error, string solutionPath, string key);
}
