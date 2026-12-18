using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Packages;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Neuron contract for packing, installing, and uninstalling <c>.intochatkb</c> Knowledge Bundles.</summary>
public interface IKnowledgePackager
{
    Task<KnowledgeBundleInstallResult> InstallBundle(byte[] archiveBytes, CancellationToken cancellationToken = default);
    Task<KnowledgeBundleUninstallResult> UninstallBundle(string packageId, string version, CancellationToken cancellationToken = default);
}

/// <summary>
/// Per-brain neuron orchestrating <c>.intochatkb</c> Knowledge Bundle installation and provenance-scoped uninstallation.
/// Delegates all archive verification, Vault/PII gating, and provenance tracking to <see cref="KnowledgeBundleService"/>.
/// </summary>
[Neuron("apps.knowledge-packager")]
[OwnerSurface]
internal sealed class KnowledgePackagerNeuron(
    IOsKnowledgeIngestor? ingestor = null,
    KnowledgeBundleProvenanceIndex? provenanceIndex = null) : Neuron, IKnowledgePackager
{
    private readonly KnowledgeBundleService _service = new(ingestor, provenanceIndex);

    public Task<KnowledgeBundleInstallResult> InstallBundle(byte[] archiveBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_service.Install(archiveBytes, Id.Brain.Value));
    }

    public Task<KnowledgeBundleUninstallResult> UninstallBundle(string packageId, string version, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_service.Uninstall(packageId, version));
    }
}
