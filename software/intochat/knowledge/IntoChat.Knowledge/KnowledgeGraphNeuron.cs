using System.Runtime.CompilerServices;
using IntoChat.Invocation;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Knowledge;

internal static class KnowledgeGraphBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IKnowledgeGraph>(
            "knowledge.graph",
            static (sp, id) => new KnowledgeGraphNeuron(
                id,
                sp.GetRequiredService<KnowledgeArenaHost>(),
                sp));
    }
}

[Neuron("knowledge.graph")]
public sealed class KnowledgeGraphNeuron(
    NeuronId id,
    KnowledgeArenaHost arenaHost,
    IServiceProvider? services = null) : IKnowledgeGraph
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

        if (mountVerifiedScripts && pack.Scripts is { Length: > 0 } && services is not null)
        {
            var behaviorHostId = new NeuronId(Id.Brain, "app.behavior-host", "default");
            var behaviorHost = ContractGrainBridge.TryResolve(services, typeof(IBehaviorHost), behaviorHostId, out var resolved)
                && resolved is IBehaviorHost typed
                ? typed
                : services.GetRequiredService<INeuronProxies>().Get<IBehaviorHost>(behaviorHostId);
            foreach (var script in pack.Scripts)
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId) || string.IsNullOrWhiteSpace(script.CSharpSource))
                {
                    continue;
                }

                await behaviorHost.Mount(
                    script.ScriptId.Trim(),
                    script.CSharpSource,
                    script.Sha256,
                    experienceId: pack.PackId,
                    ct: ct).ConfigureAwait(true);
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
