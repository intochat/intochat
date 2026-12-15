using DigitalBrain.Capabilities;
using DigitalBrain.Operations;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

// Admission is the grant filter's: a studio reaches this neuron through its shipped Run grant on apps.artcraft-engine/{brain}/*.
[DigitalBrain.Neurons.Neuron("apps.artcraft-engine")]
internal sealed partial class ArtCraftEngineNeuron(ILogger<ArtCraftEngineNeuron> logger, IServiceProvider? services = null) : DigitalBrain.Neurons.Neuron, IArtCraftEngine
{
    // The brain's workspace, reached through the broker under the caller the runtime stamped on this call.
    private BrainWorkspaceFiles? Workspace => services?.GetService<ICapabilityBroker>() is { } broker ? new BrainWorkspaceFiles(broker, Id.Brain) : null;

    public async Task<ArtCraftEngineResult> Execute(
        string app,
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        string executionMode)
        => await ArtCraftEngineRunner.ExecuteAsync(
            app,
            instructionOrCommand,
            explicitParamsJson,
            currentDocument,
            executionMode,
            await TryGetArtCraftStudio().ConfigureAwait(true),
            vfs: Workspace,
            logger: logger,
            brain: Brain).ConfigureAwait(true);

    private async Task<IArtCraftStudio?> TryGetArtCraftStudio()
    {
        try
        {
            return Get<IArtCraftStudio>(new DigitalBrain.NeuronId(Id.Brain, "artcraft.studio", IArtCraftStudio.StudioKey));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            await Faulted("artcraft.studio.resolve", "artcraft.studio.unavailable", error).ConfigureAwait(true);
            return null;
        }
    }

    private async Task Faulted(string operation, string code, Exception error)
    {
        var detail = error.Message.Length > 500 ? error.Message[..500] : error.Message;
        try
        {
            await Publish(new OperationFaulted(operation, code, Retryable: false, detail)).ConfigureAwait(true);
        }
        catch (Exception publishError) when (publishError is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_publishing_fault(logger, publishError, operation);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "publishing {operation} fault")]
    private static partial void Warn_publishing_fault(ILogger logger, Exception exception, string operation);
}
