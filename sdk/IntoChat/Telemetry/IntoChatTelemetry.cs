using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace IntoChat.Telemetry;

/// <summary>
/// Standardized OpenTelemetry <see cref="Meter"/> and <see cref="ActivitySource"/> for IntoChat OS
/// software packages and <c>Screen&lt;TState&gt;</c> telemetry.
/// </summary>
public static class IntoChatTelemetry
{
    public const string ServiceName = "IntoChat.OS";

    public static readonly ActivitySource Activity = new(ServiceName);

    public static readonly Meter Meter = new(ServiceName);

    public static readonly Counter<long> ScreenRenders = Meter.CreateCounter<long>("intochat.screen.renders");

    public static readonly Counter<long> ScreenActions = Meter.CreateCounter<long>("intochat.screen.actions");

    public static readonly Histogram<double> AiTurnDurationMs = Meter.CreateHistogram<double>("intochat.ai.turn.duration_ms");

    public static readonly Counter<long> StorageIoBytes = Meter.CreateCounter<long>("intochat.storage.io_bytes");

    public static readonly Histogram<double> ArtCraftSaveLatencyMs = Meter.CreateHistogram<double>("intochat.artcraft.save_latency_ms");

    public static readonly Counter<long> UiWindowOpened = Meter.CreateCounter<long>("intochat.ui.window.opened");

    public static readonly Counter<long> UiCommandCenterQueries = Meter.CreateCounter<long>("intochat.ui.command_center.queries");

    public static readonly Counter<long> UiCompanionStateChanges = Meter.CreateCounter<long>("intochat.ui.companion.state_changes");

    public static readonly Counter<long> AiRouterSelectedProvider = Meter.CreateCounter<long>("intochat.ai.router.selected_provider");

    public static readonly Counter<long> AiContextFloorApplied = Meter.CreateCounter<long>("intochat.ai.context_floor_applied");

    public static readonly Counter<long> AiReasoningTagsStripped = Meter.CreateCounter<long>("intochat.ai.reasoning_tags_stripped");

    public static readonly Counter<long> AiRouteResolved = Meter.CreateCounter<long>("intochat.ai.route_resolved");

    public static readonly Counter<long> AiEngineFallback = Meter.CreateCounter<long>("intochat.ai.engine_fallback");

    public static readonly Counter<long> AiManifestVerified = Meter.CreateCounter<long>("intochat.ai.manifest_verified");

    public static readonly Histogram<double> AiEvalPassRate = Meter.CreateHistogram<double>("intochat.ai.eval_pass_rate");

    public static readonly Counter<long> AiVramFitEvaluated = Meter.CreateCounter<long>("intochat.ai.vram_fit_evaluated");

    public static readonly Histogram<double> VoiceEosToFirstAudioMs = Meter.CreateHistogram<double>("intochat.voice.eos_to_first_audio_ms");

    public static readonly Counter<long> AiToolBeltTokensSaved = Meter.CreateCounter<long>("intochat.ai.tool_belt_tokens_saved");

    public static readonly Histogram<double> EmbedCpuLatencyMs = Meter.CreateHistogram<double>("intochat.embed.cpu_latency_ms");

    public static readonly Counter<long> ProvisionerDownloadBytes = Meter.CreateCounter<long>("intochat.provisioner.download_bytes");

    public static readonly Counter<long> ProvisionerSha256Verified = Meter.CreateCounter<long>("intochat.provisioner.sha256_verified");

    public static readonly Counter<long> MemoryGovernorEvictions = Meter.CreateCounter<long>("intochat.memory_governor.evictions");

    public static readonly Histogram<double> OnboardingTimeToTier0Ms = Meter.CreateHistogram<double>("intochat.onboarding.time_to_tier0_ms");

    public static readonly Counter<long> OnboardingPathSelected = Meter.CreateCounter<long>("intochat.onboarding.path_selected");

    public static readonly Counter<long> OnboardingCompleted = Meter.CreateCounter<long>("intochat.onboarding.completed");

    public static readonly Counter<long> UiOnboardingBridgeOptedIn = Meter.CreateCounter<long>("intochat.ui.onboarding_bridge_opted_in");

    public static readonly Counter<long> UiThinkingDrawerToggled = Meter.CreateCounter<long>("intochat.ui.thinking_drawer_toggled");

    public static readonly Counter<long> SettingsAiRoleChanged = Meter.CreateCounter<long>("intochat.settings.ai_role_changed");

    public static readonly Counter<long> ChatMessagesSent = Meter.CreateCounter<long>("intochat.chat.messages.sent");

    public static readonly Counter<long> ChatCardsRendered = Meter.CreateCounter<long>("intochat.chat.cards.rendered");

    public static readonly Counter<long> SettingsSectionViewed = Meter.CreateCounter<long>("intochat.settings.section_viewed");

    public static readonly Counter<long> VaultSecretWrites = Meter.CreateCounter<long>("intochat.vault.secret_writes");

    public static readonly Counter<long> VaultSecretRotations = Meter.CreateCounter<long>("intochat.vault.secret_rotations");

    public static readonly Counter<long> MarketplaceTabViews = Meter.CreateCounter<long>("intochat.marketplace.tab_views");

    public static readonly Counter<long> MarketplaceInstalls = Meter.CreateCounter<long>("intochat.marketplace.installs");

    public static readonly Counter<long> MarketplaceSafetyScans = Meter.CreateCounter<long>("intochat.marketplace.safety_scans");

    public static readonly Counter<long> FilesSearches = Meter.CreateCounter<long>("intochat.files.searches");

    public static readonly Counter<long> FilesOpens = Meter.CreateCounter<long>("intochat.files.opens");

    public static readonly Counter<long> ArtCraftOpens = Meter.CreateCounter<long>("intochat.artcraft.opens");

    public static readonly Counter<long> ArtCraftToolInvocations = Meter.CreateCounter<long>("intochat.artcraft.tool_invocations");

    public static readonly Counter<long> NotesSaved = Meter.CreateCounter<long>("intochat.notes.saved");

    public static readonly Counter<long> TasksCreated = Meter.CreateCounter<long>("intochat.tasks.created");

    public static readonly Counter<long> SpacesMessages = Meter.CreateCounter<long>("intochat.spaces.messages");

    public static readonly Counter<long> MarkdrawRevisions = Meter.CreateCounter<long>("intochat.markdraw.revisions");

    public static readonly Counter<long> CalculatorEvaluations = Meter.CreateCounter<long>("intochat.calculator.evaluations");

    public static readonly Histogram<double> DataQueryDurationMs = Meter.CreateHistogram<double>("intochat.data.query.duration_ms");

    public static readonly Counter<long> MemoryRecalls = Meter.CreateCounter<long>("intochat.memory.recalls");

    public static readonly Counter<long> MemoryForgets = Meter.CreateCounter<long>("intochat.memory.forgets");

    public static readonly Counter<long> CallsActiveRooms = Meter.CreateCounter<long>("intochat.calls.active_rooms");

    public static readonly Counter<long> CallsTranscriptSegments = Meter.CreateCounter<long>("intochat.calls.transcript_segments");

    public static readonly Counter<long> CallsTransportMode = Meter.CreateCounter<long>("intochat.calls.transport_mode");

    public static readonly Counter<long> CallsSFrameKeyRotations = Meter.CreateCounter<long>("intochat.calls.sframe_key_rotations");

    public static readonly Counter<long> MeshDevicesPaired = Meter.CreateCounter<long>("intochat.mesh.devices_paired");

    public static readonly Counter<long> BrowserTabsOpened = Meter.CreateCounter<long>("intochat.browser.tabs_opened");

    public static readonly Counter<long> GallerySmartSearches = Meter.CreateCounter<long>("intochat.gallery.smart_searches");

    public static readonly Counter<long> DevToolsHealthChecks = Meter.CreateCounter<long>("intochat.devtools.health_checks");

    public static readonly Histogram<double> MeshGpuTokPerSec = Meter.CreateHistogram<double>("intochat.mesh.gpu_tok_per_sec");

    public static readonly Histogram<double> StoragePgQueryMs = Meter.CreateHistogram<double>("intochat.storage.pg.query_ms");

    public static readonly Histogram<double> MemoryPgVectorSearchMs = Meter.CreateHistogram<double>("intochat.memory.pgvector.search_ms");

    public static readonly Counter<long> MemoryVectorsPersisted = Meter.CreateCounter<long>("intochat.memory.vectors.persisted");

    public static readonly Histogram<double> GraphQueryMs = Meter.CreateHistogram<double>("intochat.graph.query_ms");

    public static readonly Counter<long> StorageBackupBytes = Meter.CreateCounter<long>("intochat.storage.backup_bytes");

    public static readonly Histogram<double> StorageBackupDurationMs = Meter.CreateHistogram<double>("intochat.storage.backup_duration_ms");

    public static readonly Counter<long> MeshConnectionPath = Meter.CreateCounter<long>("intochat.mesh.connection_path");

    public static readonly Histogram<double> MeshQuicRttMs = Meter.CreateHistogram<double>("intochat.mesh.quic_rtt_ms");

    public static readonly Counter<long> MeshRelayFallbackCount = Meter.CreateCounter<long>("intochat.mesh.relay_fallback_count");

    public static readonly Counter<long> MeshSyncDeltasApplied = Meter.CreateCounter<long>("intochat.mesh.sync_deltas_applied");

    public static readonly Counter<long> MeshP2pBlobBytes = Meter.CreateCounter<long>("intochat.mesh.p2p_blob_bytes");

    public static readonly Counter<long> MlsEpochCommits = Meter.CreateCounter<long>("intochat.mls.epoch_commits");

    public static readonly Counter<long> ProvisionerRuntimeBinaryInstalled = Meter.CreateCounter<long>("intochat.provisioner.runtime_binary_installed");

    public static readonly Counter<long> ProvisionerHeadVerifiedCount = Meter.CreateCounter<long>("intochat.provisioner.head_verified_count");

    public static readonly Histogram<double> StorageSidecarBootMs = Meter.CreateHistogram<double>("intochat.storage.sidecar_boot_ms");

    public static readonly Counter<long> StorageInitDbRuns = Meter.CreateCounter<long>("intochat.storage.initdb_runs");

    public static readonly Counter<long> UiPickerOneClickInstall = Meter.CreateCounter<long>("intochat.ui.picker_one_click_install");
}
