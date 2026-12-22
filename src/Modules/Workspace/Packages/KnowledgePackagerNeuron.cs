using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

public interface IKnowledgePackager
{
    Task<KnowledgeBundleInstallResult> InstallBundle(byte[] archiveBytes, CancellationToken cancellationToken = default);
    Task<KnowledgeBundleUninstallResult> UninstallBundle(string packageId, string version, CancellationToken cancellationToken = default);
}

[Neuron("apps.knowledge-packager")]
[OwnerSurface]
internal sealed class KnowledgePackagerNeuron(IOsKnowledgeIngestor? ingestor = null, KnowledgeBundleProvenanceIndex? provenanceIndex = null) : Neuron, IKnowledgePackager
{
    private readonly KnowledgeBundleService _service = new(ingestor, provenanceIndex);

    public async Task<KnowledgeBundleInstallResult> InstallBundle(byte[] archiveBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (result, graph) = _service.InstallWithGraph(archiveBytes, Id.Brain.Value);
        if (result.Succeeded && graph is not null && Context.ClassOf("ai.resonance") is not null)
        {
            _ = await Get<IResonanceField>(new DigitalBrain.NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey)).ImportKnowledgeGraph(graph, mountScripts: true, cancellationToken).ConfigureAwait(true);
        }
        return result;
    }

    public async Task<KnowledgeBundleUninstallResult> UninstallBundle(string packageId, string version, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (result, removedKnotIds) = _service.UninstallWithKnots(packageId, version);
        if (result.Succeeded && removedKnotIds.Length > 0 && Context.ClassOf("ai.resonance") is not null)
        {
            _ = await Get<IResonanceField>(new DigitalBrain.NeuronId(Id.Brain, "ai.resonance", IResonanceField.DefaultKey)).Inhibit(
                new KnotInhibition($"ctx:uninstall:{result.ProvenanceTag}", removedKnotIds, -1.0f, $"Uninstalled {result.ProvenanceTag}"),
                cancellationToken).ConfigureAwait(true);
        }
        return result;
    }
}
