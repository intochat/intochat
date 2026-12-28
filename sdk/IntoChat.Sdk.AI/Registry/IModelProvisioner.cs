using System.Text.Json.Serialization;
using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[JsonConverter(typeof(JsonStringEnumConverter<OnboardingPhase>))]
public enum OnboardingPhase
{
    Tier0Instant = 0,
    HydratingWave1 = 1,
    Ready = 2,
}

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

    Task<string> ExportOfflinePackAsync(ModelId modelId, string destinationPackPath, CancellationToken ct = default);

    [ReadOnly]
    Task<TransferSnapshot[]> ListTransfersAsync(CancellationToken ct = default);

    Task<int> ReconcileTransfersAsync(CancellationToken ct = default);

    [AlwaysInterleave]
    Task SubscribeProgressAsync(ITransferProgressObserver observer);

    [AlwaysInterleave]
    Task UnsubscribeProgressAsync(ITransferProgressObserver observer);

    [AlwaysInterleave]
    Task NotifyProgressAsync(TransferProgressTick tick);
}
