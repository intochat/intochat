using System.Diagnostics.CodeAnalysis;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Kernel;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Identity.Contracts.Entries;

namespace IntoChat.Kernel.AspireServer;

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
        AddEnum<IntoChat.Modules.Identity.Contracts.Codes.CodePurpose>(services);
        AddEnum<IntoChat.Host.Modules.ModuleState>(services);
        AddEnum<IntoChat.Host.ServiceDefaults.BindKind>(services);
        AddEnum<IntoChat.UI.StatusKind>(services);
        AddEnum<IntoChat.Modules.AI.Agents.AgentFailure>(services);
        AddEnum<IntoChat.Modules.AI.Agents.AgentRunStatus>(services);
        AddEnum<IntoChat.Modules.Flutter.Conversations.ThreadTrustPosture>(services);
        AddEnum<IntoChat.Modules.Flutter.Conversations.ThreadKind>(services);
        AddEnum<IntoChat.Modules.AI.Inference.CapabilitySupport>(services);
        AddEnum<IntoChat.Modules.AI.Media.MediaOperation>(services);
        AddEnum<IntoChat.Modules.AI.Memory.MemorySourceKind>(services);
        AddEnum<IntoChat.Modules.AI.Memory.MemoryTrustLevel>(services);
        AddEnum<IntoChat.Modules.AI.Memory.MemoryTrust>(services);
        AddEnum<IntoChat.Modules.AI.Memory.EpistemicRelationKind>(services);
        AddEnum<IntoChat.Modules.AI.Models.AiProvider>(services);
        AddEnum<IntoChat.Modules.AI.Models.Where>(services);
        AddEnum<IntoChat.Modules.AI.Models.Abilities>(services);
        AddEnum<IntoChat.Modules.AI.Models.Tier>(services);
        AddEnum<IntoChat.Modules.AI.Models.ModelRole>(services);
        AddEnum<IntoChat.Modules.AI.Resonance.CurriculumSplit>(services);
        AddNullableValue<IntoChat.Modules.AI.Resonance.CurriculumSplit>(services);
        AddEnum<IntoChat.Modules.AI.Voice.TranscriptionFormats>(services);
        AddEnum<IntoChat.Modules.AI.TaskPhase>(services);
        AddNullableValue<IntoChat.Modules.AI.TaskPhase>(services);
        AddEnum<IntoChat.Modules.AI.SteerAction>(services);
        AddNullableValue<IntoChat.Modules.AI.SteerAction>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterAppAndDeviceEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.Modules.ArtCraft.ArtCraftCapabilities>(services);
        AddEnum<IntoChat.Modules.Apps.Approvals.ApprovalKind>(services);
        AddEnum<AppStatus>(services);
        AddEnum<AppInstallStatus>(services);
        AddEnum<PresenceState>(services);
        AddEnum<FocusTone>(services);
        AddEnum<IntoChat.Modules.Devices.EnrollmentResult>(services);
        AddEnum<IntoChat.Modules.Devices.Link.LinkState>(services);
        AddEnum<IntoChat.Modules.Devices.Link.EnrollErrorKind>(services);
        AddEnum<IntoChat.Modules.Devices.Link.ProofError>(services);
        AddEnum<IntoChat.Modules.Devices.InstallState>(services);
        AddEnum<IntoChat.Accelerator>(services);
        AddEnum<IntoChat.Modules.Devices.Fit>(services);
        AddEnum<IntoChat.Modules.Flutter.Conversations.Visibility>(services);
        AddEnum<IntoChat.Modules.Google.Gmail.GmailDraftOperationStatus>(services);
        AddEnum<IntoChat.Modules.Google.Gmail.GmailAccountingStatus>(services);
        AddEnum<IntoChat.Modules.Postgres.PostgresIsolation>(services);
        AddEnum<IntoChat.Modules.Web.SearchProvider>(services);
        AddEnum<IntoChat.Host.Boot.SovereignBootMode>(services);
        AddEnum<IntoChat.Host.Custody.MasterKeyCustodyKind>(services);
        AddEnum<IntoChat.ComputeFabric.ComputePriority>(services);
        AddEnum<IntoChat.ComputeFabric.ComputeBackendKind>(services);
        AddEnum<IntoChat.SystemLifecycle.OsSlot>(services);
        AddEnum<IntoChat.SystemLifecycle.SystemUpdatePhase>(services);
        AddEnum<IntoChat.SystemLifecycle.OsInstallPhase>(services);
        AddEnum<IntoChat.SystemLifecycle.OsInstallLayoutMode>(services);
        AddEnum<IntoChat.Graph.KnotModality>(services);
        AddNullableValue<IntoChat.Graph.KnotModality>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterInfraAndModuleEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.Host.Webhooks.WebhookOutcome>(services);
        AddEnum<IntoChat.Modules.AI.Connections.InferenceNodeKind>(services);
        AddEnum<IntoChat.Modules.AI.Connections.NodeCapabilities>(services);
        AddEnum<IntoChat.Modules.AI.Memory.SessionBlockStatus>(services);
        AddEnum<IntoChat.Modules.AI.Memory.WorkingMemorySection>(services);
        AddEnum<IntoChat.Modules.AI.Memory.WorkingMemorySliceKind>(services);
        AddEnum<IntoChat.Modules.Apps.AppSettingRowKind>(services);
        AddEnum<IntoChat.Modules.Apps.DevBox.DevBoxLifecycleState>(services);
        AddEnum<IntoChat.Modules.Apps.DevBox.DevBoxPlacementKind>(services);
        AddEnum<IntoChat.Modules.Apps.DevBox.CompartmentSlotState>(services);
        AddNullableValue<IntoChat.Modules.Apps.DevBox.CompartmentSlotState>(services);
        AddEnum<IntoChat.Modules.Apps.Flows.EngineeringHarnessKind>(services);
        AddEnum<IntoChat.Modules.Apps.FriendRequestStatus>(services);
        AddEnum<IntoChat.Modules.Apps.Scripts.BehaviorMountStatus>(services);
        AddEnum<IntoChat.Modules.Apps.Tasks.TaskStatus>(services);
        AddEnum<IntoChat.Modules.Devices.ComputeConsentMode>(services);
        AddEnum<IntoChat.Modules.Devices.ComputeNodeStatus>(services);
        AddEnum<IntoChat.Modules.Mcp.McpConfirmationMode>(services);
        AddEnum<IntoChat.Modules.Microsoft.GitHub.GitHubMergeMethod>(services);
        AddEnum<IntoChat.Modules.Microsoft.GitHub.GitHubReviewVerdict>(services);
        AddEnum<IntoChat.SoftwareEngineering.EngineerMode>(services);
        RegisterRemainingModuleEnums(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterRemainingModuleEnums(IServiceCollection services)
    {
        AddEnum<IntoChat.Modules.Apps.Spaces.SpaceChannelKind>(services);
        AddEnum<IntoChat.Modules.Apps.Spaces.SpaceRole>(services);
        AddEnum<IntoChat.Modules.Apps.Spaces.RichEmbedKind>(services);
        AddEnum<IntoChat.Modules.Infrastructure.Cloud.IntoChatCloudMode>(services);
        AddEnum<IntoChat.Modules.Infrastructure.Cloud.DeviceReplicaPolicy>(services);
        AddEnum<IntoChat.CiRunners.CiRunnerSlotTier>(services);
        AddEnum<IntoChat.CiRunners.CiRunnerPodState>(services);
        AddEnum<IntoChat.Host.OciEngine.OciEnginePosture>(services);
        AddEnum<IntoChat.Modules.AI.Memory.KnowledgeIngestStatus>(services);
        AddEnum<IntoChat.Modules.Apps.Packages.PackageKind>(services);
        AddEnum<IntoChat.Modules.Apps.Packages.PackageSettingScope>(services);
        AddEnum<IntoChat.Modules.Apps.Packages.PackageSettingType>(services);
        AddEnum<IntoChat.Modules.Apps.Installations.CapabilityKind>(services);
        AddEnum<IntoChat.Modules.Apps.Session.CodebaseSelectionKind>(services);
        AddNullableValue<IntoChat.Modules.Apps.Installations.CapabilityKind>(services);
        AddNullableValue<IntoChat.Modules.Apps.Session.CodebaseSelectionKind>(services);
        AddEnum<IntoChat.Modules.Apps.SkillVisibility>(services);
        AddNullableValue<IntoChat.Modules.Apps.SkillVisibility>(services);
        AddEnum<IntoChat.Capabilities.Mesh.CapabilityGrantFailure>(services);
        AddEnum<IntoChat.Capabilities.Connections.ConnectionProbeOutcome>(services);
        AddEnum<IntoChat.Capabilities.Connections.ConnectionStatus>(services);
        AddEnum<IntegrationStatus>(services);
        AddEnum<IntoChat.Capabilities.Identity.BrainKind>(services);
        AddEnum<IntoChat.Capabilities.Identity.CallDenial>(services);
        AddEnum<IntoChat.Capabilities.Identity.GrantMode>(services);
        AddEnum<IntoChat.Capabilities.Identity.MemberRole>(services);
        AddEnum<IntoChat.Capabilities.Secrets.SecretStatus>(services);
        AddEnum<IntoChat.UI.AppLaunch>(services);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Pre-registers closed Orleans codecs, copiers, and activators for Native AOT.")]
    private static void RegisterValues(IServiceCollection services)
    {
        AddValue<IntoChat.Code>(services);
        AddNullableValue<IntoChat.Code>(services);
        AddValue<IntoChat.ConversationId>(services);
        AddNullableValue<IntoChat.ConversationId>(services);
        AddValue<IntoChat.Modules.AI.Models.ModelId>(services);
        AddNullableValue<IntoChat.Modules.AI.Models.ModelId>(services);
        AddValue<IntoChat.Modules.Devices.RuntimeId>(services);
        AddNullableValue<IntoChat.Modules.Devices.RuntimeId>(services);
        AddValue<IntoChat.Modules.Identity.Contracts.AccountId>(services);
        AddNullableValue<IntoChat.Modules.Identity.Contracts.AccountId>(services);
        AddValue<IntoChat.Modules.Flutter.Conversations.EntryId>(services);
        AddNullableValue<IntoChat.Modules.Flutter.Conversations.EntryId>(services);
        AddValue<IntoChat.Host.Primitives.SafeRelativePath>(services);
        AddNullableValue<IntoChat.Host.Primitives.SafeRelativePath>(services);
        AddValue<IntoChat.Modules.Apps.Installations.CapabilityRef>(services);
        AddNullableValue<IntoChat.Modules.Apps.Installations.CapabilityRef>(services);
        AddValue<IntoChat.Capabilities.Mesh.CapabilityGrantDecision>(services);
        AddNullableValue<IntoChat.Capabilities.Mesh.CapabilityGrantDecision>(services);
        AddValue<IntoChat.Capabilities.Mesh.ShardCid>(services);
        AddNullableValue<IntoChat.Capabilities.Mesh.ShardCid>(services);
        AddValue<IntoChat.Modules.AI.OrchestrationId>(services);
        AddNullableValue<IntoChat.Modules.AI.OrchestrationId>(services);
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
        Add<IntoChat.Modules.AI.Resonance.GiTurnReceipt>(services);
        Add<IntoChat.Modules.AI.Resonance.GiTurnReceipt[]>(services);
        Add<IntoChat.Modules.AI.Decisions.DecisionOutcomeResult>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseBuildOracleReport>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseAtlasNode>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseAtlasNode[]>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseAtlasEdge>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseAtlasEdge[]>(services);
        Add<IntoChat.Modules.Apps.Session.CodebaseAtlasSnapshot>(services);
        Add<IntoChat.Modules.AI.Orchestration>(services);
        Add<IntoChat.Modules.AI.Orchestration[]>(services);
        Add<IntoChat.Modules.AI.OrchestrationTask>(services);
        Add<IntoChat.Modules.AI.OrchestrationTask[]>(services);
    }
}
