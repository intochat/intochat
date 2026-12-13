using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

// Opens the configured solution when the silo starts so the first question does not pay for the load.
internal sealed class WorkspaceWarmup(
    IRoslynSandboxBridge bridge,
    IServiceProvider plain,
    IOptions<RoslynModuleOptions> options,
    ILogger<WorkspaceWarmup> logger) : IHostedService
{
    private readonly CancellationTokenSource _stopping = new();

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var path = options.Value.SolutionPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.CompletedTask;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            logger.LogWarning(error, "The configured solution path '{SolutionPath}' is not a valid path; the workspace stays closed until it is opened by hand.", path);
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
        try
        {
            var status = await bridge.CallRoslynAsync(
                RoslynBridgeOperations.WorkspaceOpen,
                new RoslynWorkspaceOpenWireRequest(fullPath),
                RoslynWireJsonContext.Default.RoslynWorkspaceOpenWireRequest,
                RoslynWireJsonContext.Default.RoslynWorkspaceStatusWireResponse,
                _stopping.Token).ConfigureAwait(false);
            if (status.Phase != WorkspacePhase.Ready)
            {
                return;
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            return;
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            logger.LogWarning(error, "Opening configured Roslyn solution '{SolutionPath}' failed during warmup.", fullPath);
            return;
        }

        var neuron = SiloNeurons.Get<IRoslyn>(plain, new DigitalBrain.NeuronId(new DigitalBrain.BrainId(RoslynNeuron.SystemBrain), RoslynNeuron.Type, key).FullKey());
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                await neuron.Open(new OpenWorkspace(fullPath)).ConfigureAwait(false);
                return;
            }
#pragma warning disable CA1031
            catch (Exception error)
#pragma warning restore CA1031
            {
                if (attempt == 29)
                {
                    logger.LogWarning(error, "Recording the open of {SolutionPath} on {Key} failed after {Attempts} attempts; giving up.", fullPath, key, attempt + 1);
                    return;
                }

                logger.LogDebug(error, "Recording the open of {SolutionPath} on {Key} failed; retrying.", fullPath, key);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), _stopping.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
                {
                    return;
                }
            }
        }
    }
}
