using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Confirmation;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.CiRunners;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Kernel.Auth;
using IntoChat.OS.Kernel.Mcp.Tools;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Kernel.Sandbox;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Screens;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Tools;
using IntoChat.Sdk;

namespace IntoChat.OS.Kernel.Mcp;

public sealed record ApiErrorResponse(string Error);

public sealed record WebViewTicketResponse(string EnterUrl);

internal sealed record RelateQueryWireRequest(string? Cypher, Dictionary<string, JsonElement>? Parameters);

internal sealed record ScriptCursorOpenWire(string[] Aliases, string? From);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(WebViewTicketResponse))]
[JsonSerializable(typeof(RelateQueryWireRequest))]
[JsonSerializable(typeof(ScriptCursorOpenWire))]
[JsonSerializable(typeof(SiloReport))]
[JsonSerializable(typeof(SiloStorage))]
[JsonSerializable(typeof(CanaryWrite))]
[JsonSerializable(typeof(CanaryRecord))]
[JsonSerializable(typeof(RuntimeObservation))]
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
[JsonSerializable(typeof(InternalPageReport))]
[JsonSerializable(typeof(ConfirmationInbox))]
[JsonSerializable(typeof(ConfirmationRequested))]
[JsonSerializable(typeof(ConfirmationRequested[]))]
[JsonSerializable(typeof(ConfirmationPlan))]
[JsonSerializable(typeof(ConfirmationPrincipal))]
[JsonSerializable(typeof(ConfirmationPolicy))]
[JsonSerializable(typeof(ConfirmationAction))]
[JsonSerializable(typeof(PrincipalKind))]
[JsonSerializable(typeof(ConfirmationDecisionResult))]
[JsonSerializable(typeof(CodeIndexStatus))]
[JsonSerializable(typeof(CodeSymbolSearchResult))]
[JsonSerializable(typeof(CodeFileOutline))]
[JsonSerializable(typeof(CodeCallersResult))]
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
[JsonSerializable(typeof(SiloReport))]
[JsonSerializable(typeof(SiloStorage))]
[JsonSerializable(typeof(StartupPhaseTimingSnapshot))]
[JsonSerializable(typeof(IntoChat.OS.Host.ServiceDefaults.TelemetryExportReceipt))]
[JsonSerializable(typeof(IntoChat.OS.Kernel.RuntimeShutdownEndpoints.RuntimeStatusPayload))]
[JsonSerializable(typeof(IntoChat.OS.Kernel.RuntimeShutdownEndpoints.RuntimeShutdownPayload))]
[JsonSerializable(typeof(IntoChat.OS.Kernel.RuntimeShutdownEndpoints.RuntimePowerActionRequest))]
[JsonSerializable(typeof(IntoChat.OS.Kernel.RuntimeShutdownEndpoints.RuntimePowerActionResponse))]
[JsonSerializable(typeof(McpWorkAwaitResult))]
[JsonSerializable(typeof(McpMissionAwaitResult))]
[JsonSerializable(typeof(McpChatTurnAwaitResult))]
[JsonSerializable(typeof(WorkSnapshot))]
[JsonSerializable(typeof(MissionSnapshot))]
[JsonSerializable(typeof(MissionStageSnapshot))]
[JsonSerializable(typeof(MissionStageSnapshot[]))]
[JsonSerializable(typeof(WorkspaceLease))]
[JsonSerializable(typeof(WorkspaceLease[]))]
[JsonSerializable(typeof(VerificationReceipt))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Session.CodebaseSessionInfo))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Session.CodebaseSelection))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Session.CodebaseTaskItem[]))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Session.CodebaseSymbolHit[]))]
[JsonSerializable(typeof(IntoChat.OS.Modules.Apps.Session.CodebaseTrashResult))]
[JsonSerializable(typeof(WorkPhaseState))]
[JsonSerializable(typeof(WorkBlockReason))]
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
