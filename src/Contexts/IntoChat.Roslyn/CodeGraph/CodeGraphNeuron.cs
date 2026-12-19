using DigitalBrain.Neurons;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.Roslyn;

[Neuron(Type), StatelessNeuron]
internal sealed class CodeGraphNeuron(
    IServiceProvider? services = null,
    IRoslynSandboxBridge? bridge = null,
    IOptions<RoslynModuleOptions>? options = null) : DigitalBrain.Neurons.Neuron, ICodeGraph
{
    internal const string Type = "roslyn.codegraph";

    private IRoslynSandboxBridge ResolveBridge()
        => bridge
            ?? services?.GetService(typeof(IRoslynSandboxBridge)) as IRoslynSandboxBridge
            ?? IRoslynSandboxBridge.TestDefault
            ?? UnconfiguredRoslynSandboxBridge.Instance;

    private (string[]? AllowedRoots, Dictionary<string, string>? Repositories) ResolveConfig()
    {
        var current = (options ?? services?.GetService(typeof(IOptions<RoslynModuleOptions>)) as IOptions<RoslynModuleOptions>)?.Value;
        if (current is null)
        {
            return (null, null);
        }

        var roots = current.AllowedRoots is { Length: > 0 } ? current.AllowedRoots : null;
        var repos = current.Repositories is { Count: > 0 }
            ? new Dictionary<string, string>(current.Repositories, StringComparer.OrdinalIgnoreCase)
            : null;
        return (roots, repos);
    }

    public Task<CodeIndexStatus> IndexRepository(string repositoryPathOrId, bool force = false, CancellationToken cancellationToken = default)
    {
        var (roots, repos) = ResolveConfig();
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.CodeGraphIndex,
            new CodeGraphIndexWireRequest(repositoryPathOrId, force, roots, repos),
            RoslynWireJsonContext.Default.CodeGraphIndexWireRequest,
            RoslynWireJsonContext.Default.CodeIndexStatus,
            cancellationToken);
    }

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    public Task<CodeSymbolSearchResult> SearchSymbols(string repositoryPathOrId, string query, int limit = 20, CancellationToken cancellationToken = default)
    {
        var (roots, repos) = ResolveConfig();
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.CodeGraphSearch,
            new CodeGraphSearchWireRequest(repositoryPathOrId, query, limit, roots, repos),
            RoslynWireJsonContext.Default.CodeGraphSearchWireRequest,
            RoslynWireJsonContext.Default.CodeSymbolSearchResult,
            cancellationToken);
    }

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    public Task<CodeFileOutline> FileOutline(string repositoryPathOrId, string relativeFilePath, CancellationToken cancellationToken = default)
    {
        var (roots, repos) = ResolveConfig();
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.CodeGraphOutline,
            new CodeGraphOutlineWireRequest(repositoryPathOrId, relativeFilePath, roots, repos),
            RoslynWireJsonContext.Default.CodeGraphOutlineWireRequest,
            RoslynWireJsonContext.Default.CodeFileOutline,
            cancellationToken);
    }

    [DigitalBrain.Contracts.ReadOnlyCall, DigitalBrain.Contracts.Interleaves]
    public Task<CodeCallersResult> FindCallers(string repositoryPathOrId, string symbolName, int limit = 20, CancellationToken cancellationToken = default)
    {
        var (roots, repos) = ResolveConfig();
        return ResolveBridge().CallRoslynAsync(
            RoslynBridgeOperations.CodeGraphCallers,
            new CodeGraphCallersWireRequest(repositoryPathOrId, symbolName, limit, roots, repos),
            RoslynWireJsonContext.Default.CodeGraphCallersWireRequest,
            RoslynWireJsonContext.Default.CodeCallersResult,
            cancellationToken);
    }
}
