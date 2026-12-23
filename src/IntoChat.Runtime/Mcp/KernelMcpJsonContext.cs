using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Identity;
using IntoChat.Confirmation;
using IntoChat.Host.Http.Surface;
using IntoChat.UI;
using IntoChat.Units;
using IntoChat.CiRunners;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Kernel.Platform;
using IntoChat.Kernel.Sandbox;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Flutter.Screens;
using IntoChat.Modules.Tools;
using IntoChat.Sdk;

namespace IntoChat.Kernel.Mcp;

public sealed record ApiErrorResponse(string Error);

internal sealed record RelateQueryWireRequest(string? Cypher, Dictionary<string, JsonElement>? Parameters);

internal sealed record ScriptCursorOpenWire(string[] Aliases, string? From);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(RelateQueryWireRequest))]
[JsonSerializable(typeof(ScriptCursorOpenWire))]
[JsonSerializable(typeof(AppTokenService.TokenPayload))]
[JsonSerializable(typeof(IReadOnlyList<NeuronInstance>))]
[JsonSerializable(typeof(NeuronInstance[]))]
[JsonSerializable(typeof(NeuronInstance))]
[JsonSerializable(typeof(IReadOnlyList<NeuronTypeHit>))]
[JsonSerializable(typeof(NeuronTypeHit[]))]
[JsonSerializable(typeof(NeuronTypeHit))]
[JsonSerializable(typeof(IReadOnlyList<ScreenSummary>))]
[JsonSerializable(typeof(ScreenSummary[]))]
[JsonSerializable(typeof(ScreenSummary))]
[JsonSerializable(typeof(ScreenSnapshot))]
[JsonSerializable(typeof(ScreenActionResult))]
[JsonSerializable(typeof(ComposedViewSpec))]
[JsonSerializable(typeof(ComposedNodeSpec))]
[JsonSerializable(typeof(ComposedNodeSpec[]))]
[JsonSerializable(typeof(ActionBinding))]
[JsonSerializable(typeof(ActionBinding[]))]
[JsonSerializable(typeof(DynamicScreenComposeResult))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(View))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(Member))]
[JsonSerializable(typeof(Grant))]
[JsonSerializable(typeof(Grant[]))]
[JsonSerializable(typeof(IReadOnlyList<Grant>))]
[JsonSerializable(typeof(AppPackage))]
[JsonSerializable(typeof(AppInstallRequest))]
[JsonSerializable(typeof(AppBundle))]
[JsonSerializable(typeof(NotificationRequest))]
[JsonSerializable(typeof(ConfirmationRequested))]
[JsonSerializable(typeof(ConfirmationRequested[]))]
[JsonSerializable(typeof(ConfirmationRequest))]
[JsonSerializable(typeof(ConfirmationAnswer))]
[JsonSerializable(typeof(ConfirmationDecisionResult))]
[JsonSerializable(typeof(FlutterWidgetTree))]
[JsonSerializable(typeof(FlutterRuntimeErrors))]
[JsonSerializable(typeof(FlutterReloadResult))]
[JsonSerializable(typeof(ArtCraftStudiosListResult))]
[JsonSerializable(typeof(ArtCraftStudioSummary))]
[JsonSerializable(typeof(ArtCraftStudioSummary[]))]
[JsonSerializable(typeof(ArtCraftStudioToolsResult))]
[JsonSerializable(typeof(ArtCraftToolCallResult))]
[JsonSerializable(typeof(ToolDescriptor))]
[JsonSerializable(typeof(ToolDescriptor[]))]
[JsonSerializable(typeof(ToolBlob))]
[JsonSerializable(typeof(ToolBlob[]))]
[JsonSerializable(typeof(ArtCraftWorkspaceListResult))]
[JsonSerializable(typeof(ArtCraftWorkspaceEntry))]
[JsonSerializable(typeof(ArtCraftWorkspaceEntry[]))]
[JsonSerializable(typeof(ArtCraftWorkspaceWriteResult))]
[JsonSerializable(typeof(ArtCraftWorkspaceReadResult))]
[JsonSerializable(typeof(IntoChat.Kernel.RuntimeShutdownEndpoints.RuntimeStatusPayload))]
[JsonSerializable(typeof(IntoChat.Kernel.RuntimeShutdownEndpoints.RuntimeShutdownPayload))]
[JsonSerializable(typeof(McpOrchestrationAwaitResult))]
[JsonSerializable(typeof(McpChatTurnAwaitResult))]
[JsonSerializable(typeof(Orchestration))]
[JsonSerializable(typeof(Orchestration[]))]
[JsonSerializable(typeof(OrchestrationTask))]
[JsonSerializable(typeof(OrchestrationTask[]))]
[JsonSerializable(typeof(OrchestrationTaskSpec))]
[JsonSerializable(typeof(OrchestrationTaskPatch))]
[JsonSerializable(typeof(OrchestrationSteer))]
[JsonSerializable(typeof(IntoChat.Modules.Apps.Session.CodebaseSessionInfo))]
[JsonSerializable(typeof(IntoChat.Modules.Apps.Session.CodebaseSelection))]
[JsonSerializable(typeof(IntoChat.Modules.Apps.Session.CodebaseTaskItem[]))]
[JsonSerializable(typeof(IntoChat.Modules.Apps.Session.CodebaseSymbolHit[]))]
[JsonSerializable(typeof(IntoChat.Modules.Apps.Session.CodebaseTrashResult))]
[JsonSerializable(typeof(TaskPhase))]
[JsonSerializable(typeof(SteerAction))]
[JsonSerializable(typeof(CurriculumSplit))]
[JsonSerializable(typeof(CurriculumEpisode))]
[JsonSerializable(typeof(CurriculumEpisode[]))]
[JsonSerializable(typeof(EpisodeVerdict))]
[JsonSerializable(typeof(BrainIntelligenceScorecard))]
[JsonSerializable(typeof(BrainIntelligenceScorecard[]))]
[JsonSerializable(typeof(GiTurnReceipt))]
[JsonSerializable(typeof(GiTurnReceipt[]))]
[JsonSerializable(typeof(DecisionOutcomeResult))]
[JsonSerializable(typeof(CompiledHeadBlobRef))]
[JsonSerializable(typeof(CompiledHeadBlobRef[]))]
[JsonSerializable(typeof(EvalCertificate))]
[JsonSerializable(typeof(SkillManifest))]
[JsonSerializable(typeof(SkillManifest[]))]
[JsonSerializable(typeof(SkillWeightBlob))]
[JsonSerializable(typeof(SkillWeightBlob[]))]
[JsonSerializable(typeof(SkillBundle))]
[JsonSerializable(typeof(SkillSharePayload))]
[JsonSerializable(typeof(SkillSafetyScanReport))]
[JsonSerializable(typeof(SkillPackResult))]
[JsonSerializable(typeof(SkillMasteryReport))]
[JsonSerializable(typeof(IntoChat.Mesh.MeshSharedSkillCard))]
[JsonSerializable(typeof(IntoChat.Mesh.MeshSharedSkillCard[]))]
[JsonSerializable(typeof(IntoChat.Mesh.MeshSharedSkillReceipt))]
[JsonSerializable(typeof(DevContainerSlotResult))]
[JsonSerializable(typeof(DevContainerSlotResult[]))]
[JsonSerializable(typeof(DevContainerStatusResult))]
[JsonSerializable(typeof(DevContainerExecResult))]
[JsonSerializable(typeof(DevContainerFsResult))]
[JsonSerializable(typeof(DevContainerReleaseResult))]
[JsonSerializable(typeof(CiRunnerPoolSnapshot))]
[JsonSerializable(typeof(CiRunnerTierBudget))]
[JsonSerializable(typeof(CiRunnerTierBudget[]))]
[JsonSerializable(typeof(CiRunnerPodStatus))]
[JsonSerializable(typeof(CiRunnerPodStatus[]))]
[JsonSerializable(typeof(CiRunnerStatusResult))]
[JsonSerializable(typeof(CiRunnerLogsResult))]
[JsonSerializable(typeof(CiRunnerDispatchResult))]
[JsonSerializable(typeof(BrainSynapseDto))]
[JsonSerializable(typeof(BrainSynapseDto[]))]
[JsonSerializable(typeof(BrainSynapseInputDto))]
[JsonSerializable(typeof(BrainSynapseInputDto[]))]
[JsonSerializable(typeof(BrainImpulseDto))]
[JsonSerializable(typeof(BrainImpulseDto[]))]
[JsonSerializable(typeof(BrainMountResult))]
[JsonSerializable(typeof(BrainSendResult))]
[JsonSerializable(typeof(BrainPropagateResult))]
[JsonSerializable(typeof(BrainLearnResult))]
[JsonSerializable(typeof(BrainMergeResult))]
[JsonSerializable(typeof(BrainReloadResult))]
internal sealed partial class KernelMcpJsonContext : JsonSerializerContext;
