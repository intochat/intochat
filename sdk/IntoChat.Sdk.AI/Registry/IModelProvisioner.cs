using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IModelProvisioner : INeuron
{
    public const string TypeName = "os.ai.provisioner";
    public const string DefaultKey = "default";

    [ReadOnly]
    Task<HardwareCapabilityProfile> ProbeHardwareAsync(CancellationToken ct = default);

    Task<DownloadJob> EnsureInstalledAsync(ModelId modelId, bool promoteRoleWhenReady = false, CancellationToken ct = default);

    Task PauseAsync(ModelId modelId, CancellationToken ct = default);

    Task ResumeAsync(ModelId modelId, CancellationToken ct = default);

    Task UninstallAsync(ModelId modelId, CancellationToken ct = default);

    Task<DownloadJob> ImportOfflinePackAsync(string packFilePath, CancellationToken ct = default);
}
