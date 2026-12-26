using IntoChat.Invocation;
using IntoChat.Knowledge.Contracts;
using IntoChat.AI.Resonance;
using IntoChat.Apps.Scripts;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Knowledge;

[Neuron("knowledge.graph", Stateless = true)]
public sealed class KnowledgeGraphNeuron(
    NeuronId id,
    KnowledgeArenaHost arenaHost,
    IContractBridgeResolver? contractBridge = null,
    INeuronProxies? proxies = null) : IKnowledgeGraph
{
    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    public Task<PortableKnowledgeGraph> ExportPackAsync(
        string packId,
        string? domainPrefix = null,
        CancellationToken ct = default)
        => arenaHost.ExportPackAsync(Id.Brain, packId, domainPrefix, ct);

    public async Task<int> ImportPackAsync(
        PortableKnowledgeGraph pack,
        bool mountVerifiedScripts = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var importedKnots = await arenaHost.ImportPackAsync(Id.Brain, pack, ct).ConfigureAwait(true);
        var mountedScripts = 0;

        if (mountVerifiedScripts && pack.Scripts is { Length: > 0 } && (contractBridge is not null || proxies is not null))
        {
            var softwareHostId = new NeuronId(Id.Brain, IntoChat.Sdk.Sandbox.ISoftwareHost.TypeName, IntoChat.Sdk.Sandbox.ISoftwareHost.DefaultKey);
            var softwareHost = contractBridge is not null && contractBridge.TryResolve<IntoChat.Sdk.Sandbox.ISoftwareHost>(softwareHostId, out var resolved) && resolved is not null
                ? resolved
                : proxies!.Get<IntoChat.Sdk.Sandbox.ISoftwareHost>(softwareHostId);
            foreach (var script in pack.Scripts)
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId) || string.IsNullOrWhiteSpace(script.CSharpSource))
                {
                    continue;
                }

                await softwareHost.MountAsync(
                    script.ScriptId.Trim(),
                    script.CSharpSource,
                    featureGherkin: null,
                    script.Sha256,
                    ct: ct);
                mountedScripts++;
            }
        }

        return importedKnots + mountedScripts;
    }

    public Task<PortableKnowledgeMergeOutcome> MergePackAsync(
        PortableKnowledgeGraph pack,
        CancellationToken ct = default)
        => arenaHost.MergeUpstreamPackAsync(Id.Brain, pack, ct);
}
