using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Flutter;

/// <summary>
/// Publishes the live Flutter widget tree and runtime errors from the running app's VM service.
/// There is no fallback tree: an unconfigured or stopped app throws an error naming the setting.
/// </summary>
[Neuron("flutter.ui"), StatelessNeuron]
internal sealed class FlutterUiNeuron(IOptions<FlutterModuleOptions> options) : DigitalBrain.Neurons.Neuron, IFlutter
{
    [ReadOnlyCall]
    public async Task<FlutterWidgetTree> WidgetTree(bool summaryOnly = true, CancellationToken cancellationToken = default)
    {
        await using var client = await ConnectAsync(cancellationToken);
        var json = await client.WidgetTreeJsonAsync(summaryOnly, cancellationToken);
        return new FlutterWidgetTree(json, Context.Time.GetUtcNow());
    }

    [ReadOnlyCall]
    public async Task<FlutterRuntimeErrors> RuntimeErrors(CancellationToken cancellationToken = default)
    {
        await using var client = await ConnectAsync(cancellationToken);
        var errors = await client.RuntimeErrorsAsync(cancellationToken);
        return new FlutterRuntimeErrors(errors, Context.Time.GetUtcNow());
    }

    public async Task<FlutterReloadResult> HotReload(CancellationToken cancellationToken = default)
    {
        await using var client = await ConnectAsync(cancellationToken);
        try
        {
            await client.ReassembleAsync(cancellationToken);
            return new FlutterReloadResult(true, null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new FlutterReloadResult(false, error.Message);
        }
    }

    private Task<FlutterVmClient> ConnectAsync(CancellationToken cancellationToken)
        => FlutterVmClient.ConnectAsync(options.Value.VmServiceUri, cancellationToken);
}
