using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;
using IntoChat.Neurons;

namespace IntoChat.Knowledge;

[Neuron("knowledge.graph")]
public sealed class KnowledgeGraphNeuron(KnowledgeArenaHost arenaHost) : Neuron, IKnowledgeGraph
{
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

        if (mountVerifiedScripts && pack.Scripts is { Length: > 0 })
        {
            var behaviorHost = Brain.Get<IBehaviorHost>();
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
}
