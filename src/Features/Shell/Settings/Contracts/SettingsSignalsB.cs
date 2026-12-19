using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Infrastructure.Cloud;

namespace IntoChat.OS.Apps.Settings;

[Signal("settings.app-setting")] public sealed record SettingsAppSettingApply(string App = "", string RowId = "", bool? On = null) : Signal;
[Signal("settings.app-filter")] public sealed record SettingsAppFilter(string? Value = null) : Signal;
[Signal("settings.app-schema")] public sealed record SettingsAppToggleSchema(string RowId = "") : Signal;
[Signal("settings.filter")] public sealed record SettingsFilter(string? Value = null) : Signal;
[Signal("settings.memory-search")] public sealed record SettingsMemorySearch(string? Value = null) : Signal;
[Signal("settings.memory-scope")] public sealed record SettingsMemorySetScope(string Scope = "all") : Signal;

[Signal("settings.memory-save-rule")]
public sealed record SettingsMemorySaveRule(string Subject = "", string RuleText = "", string Scope = "owner", int Importance = 9, string? ReplaceId = null) : Signal;

[Signal("settings.memory-save-fact")]
public sealed record SettingsMemorySaveFact(string Subject = "", string Text = "", int Importance = 5, string? ReplaceId = null) : Signal;

[Signal("settings.memory-begin-edit")] public sealed record SettingsMemoryBeginEdit(string ItemId = "") : Signal;
[Signal("settings.memory-cancel-edit")] public sealed record SettingsMemoryCancelEdit : Signal;
[Signal("settings.memory-delete")] public sealed record SettingsMemoryDelete(string ItemId = "") : Signal;
[Signal("settings.memory-undo-delete")] public sealed record SettingsMemoryUndoDelete : Signal;
[Signal("settings.memory-export")] public sealed record SettingsMemoryExport : Signal;
[Signal("settings.memory-clear-export")] public sealed record SettingsMemoryClearExport : Signal;
[Signal("settings.memory-clear-input")] public sealed record SettingsMemoryClearInput(string? Value = null) : Signal;
[Signal("settings.memory-bulk-clear")] public sealed record SettingsMemoryBulkClear(string Confirmation = "") : Signal;
[Signal("settings.submit-sheet")] public sealed record SettingsSubmitSheet(string Sheet = "", IReadOnlyDictionary<string, string>? Values = null) : Signal;
[Signal("settings.set-conflict-policy")] public sealed record SettingsSetConflictPolicy(string Policy = "fail") : Signal;
[Signal("settings.set-toggle")] public sealed record SettingsSetToggle(string Key = "", bool IsOn = false) : Signal;
[Signal("settings.set-appearance")] public sealed record SettingsSetAppearance(string Key = "", string Value = "") : Signal;
[Signal("settings.inline-save")] public sealed record SettingsInlineSave(string Field = "", string? Value = null) : Signal;
[Signal("settings.submit-form")] public sealed record SettingsSubmitForm(string Form = "", IReadOnlyDictionary<string, string>? Values = null) : Signal;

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
public sealed record SettingsUpdateGpuSharePolicy(bool AllowPair = true, bool AllowMeshFriends = false, int MinBatteryPercent = 40, int MaxTempC = 83, bool PauseDuringVoiceCall = true) : Signal;

[Signal("settings.compute.pair-pin-start")] public sealed record SettingsStartNvidiaPairPin(string ClusterLabel = "Personal RTX Cluster") : Signal;
[Signal("settings.compute.pair-pin-complete")] public sealed record SettingsCompleteNvidiaPairPin(string PeerEndpoint = "", string SixDigitPin = "") : Signal;
[Signal("settings.compute.pair-node-remove")] public sealed record SettingsRemoveNvidiaPairNode(string NodeId = "") : Signal;
[Signal("settings.compute.mesh-peer-revoke")] public sealed record SettingsRevokeMeshPeer(string PeerId = "") : Signal;
[Signal("settings.system-update.check")] public sealed record SettingsCheckSystemUpdate : Signal;
[Signal("settings.system-update.stage")] public sealed record SettingsStageSystemUpdate : Signal;
[Signal("settings.system-update.reboot")] public sealed record SettingsRebootIntoUpdate : Signal;
[Signal("settings.system-update.selftest")] public sealed record SettingsRunSiliconSelfTest : Signal;
[Signal("settings.pinvault.unlock-gui")] public sealed record SettingsUnlockPinVaultGui(string? EntryName = null) : Signal;
[Signal("settings.pinvault.migrate-legacy")] public sealed record SettingsMigratePinVaultLegacy(string? EntryName = null) : Signal;
[Signal("settings.mesh.generate-invite")] public sealed record SettingsGenerateSovereignMeshInvite(string DisplayName = "") : Signal;
[Signal("settings.mesh.accept-invite")] public sealed record SettingsAcceptSovereignMeshInvite(string InviteUri = "") : Signal;

[Signal("settings.cloud-vfs.configure-mode")]
public sealed record SettingsConfigureIntoChatCloudMode(
    IntoChatCloudMode Mode = IntoChatCloudMode.PrivateMeshOnly,
    DeviceReplicaPolicy ReplicaPolicy = DeviceReplicaPolicy.SmartLruCache,
    long? CacheLimitBytes = null) : Signal;

[Signal("settings.cloud-vfs.sync-now")] public sealed record SettingsSyncIntoChatCloud(string? BackendId = null) : Signal;
