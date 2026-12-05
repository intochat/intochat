using DigitalBrain.Capabilities;
using DigitalBrain.Log;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

// Admission is the grant filter's: a studio reaches this neuron through its shipped Run grant on apps.artcraft-engine/{brain}/*.
[DigitalBrain.Neurons.Neuron("apps.artcraft-engine")]
internal sealed class ArtCraftEngineNeuron(IServiceProvider? services = null) : DigitalBrain.Neurons.Neuron, IArtCraftEngine
{
    // The brain's workspace, reached through the broker under the caller the runtime stamped on this call.
    private BrainWorkspaceFiles? Workspace => services?.GetService<ICapabilityBroker>() is { } broker ? new BrainWorkspaceFiles(broker, Id.Brain) : null;

    public Task<ArtCraftEngineResult> Execute(
        string app,
        string? instructionOrCommand,
        string? explicitParamsJson,
        string? currentDocument,
        string executionMode)
        => ArtCraftEngineRunner.ExecuteAsync(
            app,
            instructionOrCommand,
            explicitParamsJson,
            currentDocument,
            executionMode,
            TryGetArtCraftStudio(),
            TryGetMcpServer,
            vfs: Workspace);

    private IArtCraftStudio? TryGetArtCraftStudio()
    {
        try
        {
            return Get<IArtCraftStudio>(new DigitalBrain.NeuronId(Id.Brain, IArtCraftStudio.StudioKey, IArtCraftStudio.StudioKey));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var logger = services?.GetService<ILoggerFactory>()?.CreateLogger<ArtCraftEngineNeuron>() ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftEngineNeuron>.Instance;
            logger.LogSwallowed(error, "resolving optional ArtCraft studio neuron");
            return null;
        }
    }

    private IMcpToolConnection? TryGetMcpServer(string mcpKey)
    {
        try
        {
            var key = mcpKey.Contains('/', StringComparison.Ordinal)
                ? mcpKey[(mcpKey.IndexOf('/', StringComparison.Ordinal) + 1)..]
                : mcpKey;
            return Get<IMcpToolConnection>(new DigitalBrain.NeuronId(Id.Brain, IMcpToolConnection.TypeName, key));
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var logger = services?.GetService<ILoggerFactory>()?.CreateLogger<ArtCraftEngineNeuron>() ?? global::Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtCraftEngineNeuron>.Instance;
            logger.LogSwallowed(error, "resolving optional ArtCraft MCP server neuron");
            return null;
        }
    }
}
