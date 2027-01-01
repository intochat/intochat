using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Tools.Work;

namespace IntoChat.Sdk.AI.Models;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ModelCard))]
[JsonSerializable(typeof(ModelCard[]))]
[JsonSerializable(typeof(RoleMap))]
[JsonSerializable(typeof(ModelId))]
[JsonSerializable(typeof(ModelPrompt))]
[JsonSerializable(typeof(ModelReply))]
[JsonSerializable(typeof(ResolvedRoute))]
[JsonSerializable(typeof(ModelRegistrySnapshot))]
[JsonSerializable(typeof(ModelManifest))]
[JsonSerializable(typeof(ModelManifest[]))]
[JsonSerializable(typeof(ModelArtifact))]
[JsonSerializable(typeof(HardwareTier))]
[JsonSerializable(typeof(AiEnterprisePolicy))]
[JsonSerializable(typeof(TransferSnapshot))]
[JsonSerializable(typeof(TransferSnapshot[]))]
[JsonSerializable(typeof(DownloadJob))]
[JsonSerializable(typeof(DownloadJob[]))]
[JsonSerializable(typeof(TransferProgressTick))]
[JsonSerializable(typeof(ProvisionerInstallRequest))]
[JsonSerializable(typeof(OnboardingPhase))]
[JsonSerializable(typeof(HardwareCapabilityProfile))]
[JsonSerializable(typeof(VramFitReport))]
[JsonSerializable(typeof(LocalModelReadinessSnapshot))]
[JsonSerializable(typeof(OrchestrationChangedSignal))]
[JsonSerializable(typeof(OrchestrationSpawnRequest))]
[JsonSerializable(typeof(OrchestrationSteerRequest))]
[JsonSerializable(typeof(OrchestrationStepDto))]
[JsonSerializable(typeof(OrchestrationStepDto[]))]
[JsonSerializable(typeof(OrchestrationRunDto))]
[JsonSerializable(typeof(OrchestrationRunDto[]))]
[JsonSerializable(typeof(AiModality))]
[JsonSerializable(typeof(ModelModeDescriptorDto))]
[JsonSerializable(typeof(ModelModeDescriptorDto[]))]
[JsonSerializable(typeof(ModelFabricCapabilitiesDto))]
[JsonSerializable(typeof(FabricChatRequest))]
[JsonSerializable(typeof(VoiceSessionConfig))]
[JsonSerializable(typeof(VoiceSessionHandle))]
[JsonSerializable(typeof(ProviderRouterSnapshotDto))]
[JsonSerializable(typeof(SparkClusterConfig))]
public sealed partial class AiContractsJson : JsonSerializerContext
{
    public static bool TryGetMetadata<T>(JsonSerializerOptions options, out JsonTypeInfo<T>? info)
        => options.TryGetTypeInfo(out info);
}
