using System.Diagnostics.CodeAnalysis;
using IntoChat.OS.Capabilities.Connections.Integrations;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Host.Kernel;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Entries;

namespace IntoChat.OS.Kernel.AspireServer;

internal static partial class OrleansAotResponses
{
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    public static void Register(IServiceCollection services)
    {
        RegisterCoreAndAiEnums(services);
        RegisterAppAndDeviceEnums(services);
        RegisterInfraAndModuleEnums(services);
        RegisterValues(services);
        RegisterResponses(services);
        PreserveHttpAwaitableTypes();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterCoreAndAiEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.Sdk.FolderAccess>(services);
        AddEnum<IntoChat.Sdk.NotificationPriority>(services);
        AddEnum<EntryKind>(services);
        AddEnum<IntoChat.OS.Modules.Identity.Contracts.Codes.CodePurpose>(services);
        AddEnum<IntoChat.OS.Host.Modules.ModuleState>(services);
        AddEnum<IntoChat.OS.Host.ServiceDefaults.BindKind>(services);
        AddEnum<IntoChat.OS.UI.StatusKind>(services);
        AddEnum<IntoChat.OS.Modules.AI.Agents.AgentFailure>(services);
        AddEnum<IntoChat.OS.Modules.AI.Agents.AgentRunStatus>(services);
        AddEnum<IntoChat.OS.Modules.Flutter.Conversations.ThreadTrustPosture>(services);
        AddEnum<IntoChat.OS.Modules.Flutter.Conversations.ThreadKind>(services);
        AddEnum<IntoChat.OS.Modules.AI.Inference.CapabilitySupport>(services);
        AddEnum<IntoChat.OS.Modules.AI.Media.MediaOperation>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.MemorySourceKind>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.MemoryTrustLevel>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.MemoryTrust>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.EpistemicRelationKind>(services);
        AddEnum<IntoChat.OS.Modules.AI.Models.AiProvider>(services);
        AddEnum<IntoChat.OS.Modules.AI.Models.Where>(services);
        AddEnum<IntoChat.OS.Modules.AI.Models.Abilities>(services);
        AddEnum<IntoChat.OS.Modules.AI.Models.Tier>(services);
        AddEnum<IntoChat.OS.Modules.AI.Models.ModelRole>(services);
        AddEnum<IntoChat.OS.Modules.AI.Resonance.CurriculumSplit>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Resonance.CurriculumSplit>(services);
        AddEnum<IntoChat.OS.Modules.AI.Voice.TranscriptionFormats>(services);
        AddEnum<IntoChat.OS.Modules.AI.Orchestration.MissionStatus>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Orchestration.MissionStatus>(services);
        AddEnum<IntoChat.OS.Modules.AI.Orchestration.MissionStageStatus>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Orchestration.MissionStageStatus>(services);
        AddEnum<IntoChat.OS.Modules.AI.Orchestration.WorkspaceIsolation>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Orchestration.WorkspaceIsolation>(services);
        AddEnum<IntoChat.OS.Modules.AI.Orchestration.VerificationPolicy>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Orchestration.VerificationPolicy>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterAppAndDeviceEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.OS.Modules.ArtCraft.ArtCraftCapabilities>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Approvals.ApprovalKind>(services);
        AddEnum<AppStatus>(services);
        AddEnum<AppInstallStatus>(services);
        AddEnum<PresenceState>(services);
        AddEnum<FocusTone>(services);
        AddEnum<IntoChat.OS.Modules.Devices.EnrollmentResult>(services);
        AddEnum<IntoChat.OS.Modules.Devices.Link.LinkState>(services);
        AddEnum<IntoChat.OS.Modules.Devices.Link.EnrollErrorKind>(services);
        AddEnum<IntoChat.OS.Modules.Devices.Link.ProofError>(services);
        AddEnum<IntoChat.OS.Modules.Devices.InstallState>(services);
        AddEnum<IntoChat.OS.Accelerator>(services);
        AddEnum<IntoChat.OS.Modules.Devices.Fit>(services);
        AddEnum<IntoChat.OS.Modules.Flutter.Conversations.Visibility>(services);
        AddEnum<IntoChat.OS.Modules.Google.Gmail.GmailDraftOperationStatus>(services);
        AddEnum<IntoChat.OS.Modules.Google.Gmail.GmailAccountingStatus>(services);
        AddEnum<IntoChat.OS.Modules.Postgres.PostgresIsolation>(services);
        AddEnum<IntoChat.OS.Modules.Web.SearchProvider>(services);
        AddEnum<IntoChat.OS.Host.Boot.SovereignBootMode>(services);
        AddEnum<IntoChat.OS.Host.Custody.MasterKeyCustodyKind>(services);
        AddEnum<IntoChat.ComputeFabric.ComputePriority>(services);
        AddEnum<IntoChat.ComputeFabric.ComputeBackendKind>(services);
        AddEnum<IntoChat.SystemLifecycle.OsSlot>(services);
        AddEnum<IntoChat.SystemLifecycle.SystemUpdatePhase>(services);
        AddEnum<IntoChat.SystemLifecycle.OsInstallPhase>(services);
        AddEnum<IntoChat.SystemLifecycle.OsInstallLayoutMode>(services);
        AddEnum<IntoChat.OS.Graph.KnotModality>(services);
        AddNullableValue<IntoChat.OS.Graph.KnotModality>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterInfraAndModuleEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.OS.Host.Webhooks.WebhookOutcome>(services);
        AddEnum<IntoChat.OS.Modules.AI.Connections.InferenceNodeKind>(services);
        AddEnum<IntoChat.OS.Modules.AI.Connections.NodeCapabilities>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.SessionBlockStatus>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.WorkingMemorySection>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.WorkingMemorySliceKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.AppSettingRowKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.DevBox.DevBoxLifecycleState>(services);
        AddEnum<IntoChat.OS.Modules.Apps.DevBox.DevBoxPlacementKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.DevBox.CompartmentSlotState>(services);
        AddNullableValue<IntoChat.OS.Modules.Apps.DevBox.CompartmentSlotState>(services);
        AddEnum<IntoChat.OS.Modules.Apps.DevBox.DevBoxRoslynEditKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Flows.EngineeringHarnessKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.FriendRequestStatus>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Scripts.BehaviorMountStatus>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Tasks.TaskStatus>(services);
        AddEnum<IntoChat.OS.Modules.Devices.ComputeConsentMode>(services);
        AddEnum<IntoChat.OS.Modules.Devices.ComputeNodeStatus>(services);
        AddEnum<IntoChat.OS.Modules.Mcp.McpConfirmationMode>(services);
        AddEnum<IntoChat.OS.Modules.Microsoft.GitHub.GitHubMergeMethod>(services);
        AddEnum<IntoChat.OS.Modules.Microsoft.GitHub.GitHubReviewVerdict>(services);
        AddEnum<IntoChat.SoftwareEngineering.EngineerMode>(services);
        RegisterRemainingModuleEnums(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterRemainingModuleEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.OS.Modules.Apps.Spaces.SpaceChannelKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Spaces.SpaceRole>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Spaces.RichEmbedKind>(services);
        AddEnum<IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudMode>(services);
        AddEnum<IntoChat.OS.Modules.Infrastructure.Cloud.DeviceReplicaPolicy>(services);
        AddEnum<IntoChat.CiRunners.CiRunnerSlotTier>(services);
        AddEnum<IntoChat.CiRunners.CiRunnerPodState>(services);
        AddEnum<IntoChat.OS.Host.OciEngine.OciEnginePosture>(services);
        AddEnum<IntoChat.OS.Modules.AI.Memory.KnowledgeIngestStatus>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Packages.PackageKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Packages.PackageSettingScope>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Packages.PackageSettingType>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Installations.CapabilityKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.Session.CodebaseSelectionKind>(services);
        AddNullableValue<IntoChat.OS.Modules.Apps.Installations.CapabilityKind>(services);
        AddNullableValue<IntoChat.OS.Modules.Apps.Session.CodebaseSelectionKind>(services);
        AddEnum<IntoChat.OS.Modules.Apps.SkillVisibility>(services);
        AddNullableValue<IntoChat.OS.Modules.Apps.SkillVisibility>(services);
        AddEnum<IntoChat.OS.Capabilities.Mesh.CapabilityGrantFailure>(services);
        AddEnum<IntoChat.OS.Capabilities.Connections.ConnectionProbeOutcome>(services);
        AddEnum<IntoChat.OS.Capabilities.Connections.ConnectionStatus>(services);
        AddEnum<IntegrationStatus>(services);
        AddEnum<IntoChat.OS.Capabilities.Identity.BrainKind>(services);
        AddEnum<IntoChat.OS.Capabilities.Identity.CallDenial>(services);
        AddEnum<IntoChat.OS.Capabilities.Identity.GrantMode>(services);
        AddEnum<IntoChat.OS.Capabilities.Identity.MemberRole>(services);
        AddEnum<IntoChat.OS.Capabilities.Secrets.SecretStatus>(services);
        AddEnum<IntoChat.OS.UI.AppLaunch>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterValues(IServiceCollection services)
    {
        AddValue<IntoChat.OS.Code>(services);
        AddNullableValue<IntoChat.OS.Code>(services);
        AddValue<IntoChat.OS.ConversationId>(services);
        AddNullableValue<IntoChat.OS.ConversationId>(services);
        AddValue<IntoChat.OS.Modules.AI.Models.ModelId>(services);
        AddNullableValue<IntoChat.OS.Modules.AI.Models.ModelId>(services);
        AddValue<IntoChat.OS.Modules.Devices.RuntimeId>(services);
        AddNullableValue<IntoChat.OS.Modules.Devices.RuntimeId>(services);
        AddValue<IntoChat.OS.Modules.Identity.Contracts.AccountId>(services);
        AddNullableValue<IntoChat.OS.Modules.Identity.Contracts.AccountId>(services);
        AddValue<IntoChat.OS.Modules.Flutter.Conversations.EntryId>(services);
        AddNullableValue<IntoChat.OS.Modules.Flutter.Conversations.EntryId>(services);
        AddValue<IntoChat.OS.Host.Primitives.SafeRelativePath>(services);
        AddNullableValue<IntoChat.OS.Host.Primitives.SafeRelativePath>(services);
        AddValue<IntoChat.OS.Modules.Apps.Installations.CapabilityRef>(services);
        AddNullableValue<IntoChat.OS.Modules.Apps.Installations.CapabilityRef>(services);
        AddValue<IntoChat.OS.Capabilities.Mesh.CapabilityGrantDecision>(services);
        AddNullableValue<IntoChat.OS.Capabilities.Mesh.CapabilityGrantDecision>(services);
        AddValue<IntoChat.OS.Capabilities.Mesh.ShardCid>(services);
        AddNullableValue<IntoChat.OS.Capabilities.Mesh.ShardCid>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterResponses(IServiceCollection services)
    {
        Add<NeuronInstance[]>(services);
        Add<NeuronTypeHit[]>(services);
        Add<Feature[]>(services);
        Add<EntrySummary[]>(services);
        Add<DataQueryResult>(services);
        Add<IntoChat.OS.Modules.AI.Resonance.GiTurnReceipt>(services);
        Add<IntoChat.OS.Modules.AI.Resonance.GiTurnReceipt[]>(services);
        Add<IntoChat.OS.Modules.AI.Decisions.DecisionOutcomeResult>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseBuildOracleReport>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseAtlasNode>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseAtlasNode[]>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseAtlasEdge>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseAtlasEdge[]>(services);
        Add<IntoChat.OS.Modules.Apps.Session.CodebaseAtlasSnapshot>(services);
        Add<IntoChat.OS.Modules.AI.Orchestration.MissionSnapshot>(services);
        Add<IntoChat.OS.Modules.AI.Orchestration.MissionSnapshot[]>(services);
    }
}
