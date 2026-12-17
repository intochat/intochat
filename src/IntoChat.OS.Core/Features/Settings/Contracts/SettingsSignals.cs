using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Flutter.Compute;

namespace IntoChat.OS.Apps.Settings;

[Signal("settings.open")]
public sealed record SettingsOpen(string? Section = null) : Signal;

[Signal("settings.read")]
public sealed record SettingsRead : Signal;

[Signal("settings.refresh-connections")]
public sealed record SettingsRefreshConnections : Signal;

[Signal("settings.save-preferences")]
public sealed record SettingsSavePreferences(
    string? DisplayName = null,
    string? Theme = null,
    string? DefaultModel = null,
    string? StylePreset = null,
    string? BarLayout = null,
    string? ThemeMode = null,
    string? DesktopTone = null,
    string? Language = null,
    string? TimeZone = null,
    string? DateFormat = null) : Signal;

[Signal("settings.reload-preferences")]
public sealed record SettingsReloadPreferences : Signal;

[Signal("settings.reconcile-preferences")]
public sealed record SettingsReconcilePreferences : Signal;

[Signal("settings.navigate")]
public sealed record SettingsNavigate(string? Section = "general", string? SubPage = null, string? Sheet = null, string? SearchQuery = null) : Signal;

[Signal("settings.go-back")]
public sealed record SettingsGoBack : Signal;

[Signal("settings.clear-search")]
public sealed record SettingsClearSearch : Signal;

[Signal("settings.export-brain")]
public sealed record SettingsExportBrain : Signal;

[Signal("settings.import-brain")]
public sealed record SettingsImportBrain(string? ArchiveJson = null) : Signal;

[Signal("settings.set-variable")]
public sealed record SettingsSetVariable(string? Key = null, string? Value = null) : Signal;

[Signal("settings.set-budget")]
public sealed record SettingsSetBudget(long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros) : Signal;

[Signal("settings.connection-probe")]
public sealed record SettingsProbeConnection(string ConnectorId = "", string ConnectionId = "") : Signal;

[Signal("settings.connection-disconnect")]
public sealed record SettingsDisconnectConnection(string ConnectorId = "", string ConnectionId = "") : Signal;

[Signal("settings.device-flow-start")]
public sealed record SettingsStartDeviceFlow(string ConnectorId = "github", string ConnectionId = "main", string AuthMethodId = "", string? Target = null) : Signal;

[Signal("settings.device-flow-complete")]
public sealed record SettingsCompleteDeviceFlow(string FlowId = "") : Signal;

[Signal("settings.mcp-add")]
public sealed record SettingsMcpAdd(string? Name = null, string? Url = null, string? Title = null) : Signal;

[Signal("settings.mcp-remove")]
public sealed record SettingsMcpRemove(string? Name = null) : Signal;

[Signal("settings.launch-browser-pairing")]
public sealed record SettingsLaunchBrowserPairing(string? CloudUrl = null) : Signal;

[Signal("settings.toggle-manual-pairing")]
public sealed record SettingsToggleManualPairing : Signal;

[Signal("settings.pair-device")]
public sealed record SettingsPairDevice(string? Server = null, string? Code = null) : Signal;

[Signal("settings.disconnect-device")]
public sealed record SettingsDisconnectDevice : Signal;

[Signal("settings.mint-enrollment-code")]
public sealed record SettingsMintEnrollmentCode(string? ServerUrl = null) : Signal;

[Signal("settings.revoke-enrolled-device")]
public sealed record SettingsRevokeEnrolledDevice(string MachineId = "") : Signal;

[Signal("settings.confirm-pending-enrollment")]
public sealed record SettingsConfirmPendingEnrollment : Signal;

[Signal("settings.cancel-pending-enrollment")]
public sealed record SettingsCancelPendingEnrollment : Signal;

[Signal("settings.mint-friend-code")]
public sealed record SettingsMintFriendCode : Signal;

[Signal("settings.redeem-friend-code")]
public sealed record SettingsRedeemFriendCode(string? Code = null) : Signal;

[Signal("settings.unfriend")]
public sealed record SettingsUnfriend(string? Account = null) : Signal;

[Signal("settings.lookup-handle")]
public sealed record SettingsLookupHandle(string? Handle = null) : Signal;

[Signal("settings.set-friend-permission")]
public sealed record SettingsSetFriendPermission(string? Account = null, string? Permission = null, bool Allowed = true) : Signal;

[Signal("settings.refresh-devices")]
public sealed record SettingsRefreshDevices : Signal;

[Signal("settings.set-device-consent")]
public sealed record SettingsSetDeviceConsent(string Key, bool IsOn) : Signal;

[Signal("settings.submit-pairing")]
public sealed record SettingsSubmitPairing(IReadOnlyDictionary<string, string>? Values = null) : Signal;

[Signal("settings.stop-ino")]
public sealed record SettingsStopIno(bool CancelFlows = false, bool Confirmed = false) : Signal;

[Signal("settings.stop-ino-dismiss")]
public sealed record SettingsDismissStopIno : Signal;

[Signal("settings.resume-ino")]
public sealed record SettingsResumeIno : Signal;

[Signal("settings.app-setting")]
public sealed record SettingsAppSettingApply(string App = "", string RowId = "", bool? On = null) : Signal;

[Signal("settings.app-filter")]
public sealed record SettingsAppFilter(string? Value = null) : Signal;

[Signal("settings.app-schema")]
public sealed record SettingsAppToggleSchema(string RowId = "") : Signal;

[Signal("settings.filter")]
public sealed record SettingsFilter(string? Value = null) : Signal;

[Signal("settings.memory-search")]
public sealed record SettingsMemorySearch(string? Value = null) : Signal;

[Signal("settings.memory-scope")]
public sealed record SettingsMemorySetScope(string Scope = "all") : Signal;

[Signal("settings.memory-save-rule")]
public sealed record SettingsMemorySaveRule(
    string Subject = "",
    string RuleText = "",
    string Scope = "owner",
    int Importance = 9,
    string? ReplaceId = null) : Signal;

[Signal("settings.memory-save-fact")]
public sealed record SettingsMemorySaveFact(
    string Subject = "",
    string Text = "",
    int Importance = 5,
    string? ReplaceId = null) : Signal;

[Signal("settings.memory-begin-edit")]
public sealed record SettingsMemoryBeginEdit(string ItemId = "") : Signal;

[Signal("settings.memory-cancel-edit")]
public sealed record SettingsMemoryCancelEdit : Signal;

[Signal("settings.memory-delete")]
public sealed record SettingsMemoryDelete(string ItemId = "") : Signal;

[Signal("settings.memory-undo-delete")]
public sealed record SettingsMemoryUndoDelete : Signal;

[Signal("settings.memory-export")]
public sealed record SettingsMemoryExport : Signal;

[Signal("settings.memory-clear-export")]
public sealed record SettingsMemoryClearExport : Signal;

[Signal("settings.memory-clear-input")]
public sealed record SettingsMemoryClearInput(string? Value = null) : Signal;

[Signal("settings.memory-bulk-clear")]
public sealed record SettingsMemoryBulkClear(string Confirmation = "") : Signal;

[Signal("settings.submit-sheet")]
public sealed record SettingsSubmitSheet(string Sheet = "", IReadOnlyDictionary<string, string>? Values = null) : Signal;

[Signal("settings.set-conflict-policy")]
public sealed record SettingsSetConflictPolicy(string Policy = "fail") : Signal;

[Signal("settings.set-toggle")]
public sealed record SettingsSetToggle(string Key = "", bool IsOn = false) : Signal;

[Signal("settings.set-appearance")]
public sealed record SettingsSetAppearance(string Key = "", string Value = "") : Signal;

[Signal("settings.inline-save")]
public sealed record SettingsInlineSave(string Field = "", string? Value = null) : Signal;

[Signal("settings.submit-form")]
public sealed record SettingsSubmitForm(string Form = "", IReadOnlyDictionary<string, string>? Values = null) : Signal;

public sealed record SettingsActionResult(
    string Status,
    Rejected? Rejection = null,
    string? NavigateSection = null,
    string? NavigateSubPage = null,
    string? NavigateSheet = null)
{
    public static SettingsActionResult Refused(Rejected rejection) => new(string.Join(" ", rejection.Messages), rejection);
}

[Signal("settings.compute.update-share-policy")]
public sealed record SettingsUpdateGpuSharePolicy(
    bool AllowPair = true,
    bool AllowMeshFriends = false,
    int MinBatteryPercent = 40,
    int MaxTempC = 83,
    bool PauseDuringVoiceCall = true) : Signal;

[Signal("settings.compute.pair-pin-start")]
public sealed record SettingsStartNvidiaPairPin(string ClusterLabel = "Personal RTX Cluster") : Signal;

[Signal("settings.compute.pair-pin-complete")]
public sealed record SettingsCompleteNvidiaPairPin(string PeerEndpoint = "", string SixDigitPin = "") : Signal;

[Signal("settings.compute.pair-node-remove")]
public sealed record SettingsRemoveNvidiaPairNode(string NodeId = "") : Signal;

[Signal("settings.compute.mesh-peer-revoke")]
public sealed record SettingsRevokeMeshPeer(string PeerId = "") : Signal;

[Signal("settings.system-update.check")]
public sealed record SettingsCheckSystemUpdate : Signal;

[Signal("settings.system-update.stage")]
public sealed record SettingsStageSystemUpdate : Signal;

[Signal("settings.system-update.reboot")]
public sealed record SettingsRebootIntoUpdate : Signal;

[Signal("settings.system-update.selftest")]
public sealed record SettingsRunSiliconSelfTest : Signal;

[Signal("settings.pinvault.unlock-gui")]
public sealed record SettingsUnlockPinVaultGui(string? EntryName = null) : Signal;

[Signal("settings.pinvault.migrate-legacy")]
public sealed record SettingsMigratePinVaultLegacy(string? EntryName = null) : Signal;

[Signal("settings.mesh.generate-invite")]
public sealed record SettingsGenerateSovereignMeshInvite(string DisplayName = "") : Signal;

[Signal("settings.mesh.accept-invite")]
public sealed record SettingsAcceptSovereignMeshInvite(string InviteUri = "") : Signal;

[Signal("settings.cloud-vfs.configure-mode")]
public sealed record SettingsConfigureIntoChatCloudMode(
    IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudMode Mode = IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudMode.PrivateMeshOnly,
    IntoChat.OS.Modules.Infrastructure.Cloud.DeviceReplicaPolicy ReplicaPolicy = IntoChat.OS.Modules.Infrastructure.Cloud.DeviceReplicaPolicy.SmartLruCache,
    long? CacheLimitBytes = null) : Signal;

[Signal("settings.cloud-vfs.sync-now")]
public sealed record SettingsSyncIntoChatCloud(string? BackendId = null) : Signal;
