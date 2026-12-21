using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;

namespace IntoChat.OS.Apps.Settings;

public sealed partial class SettingsApp
{
    [On] public async Task Open(SettingsOpen r) { ArgumentNullException.ThrowIfNull(r); var (req, sub) = SplitSectionPath(r.Section); await UpdateAsync(await SyncAsync(State with { Section = string.IsNullOrWhiteSpace(req) ? State.Section : NormalizeSection(req), SubPage = sub, Sheet = null, Title = "Settings", Status = "Settings" }, true)); }
    [On] public async Task Read(SettingsRead r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State)); }
    [On] public async Task Navigate(SettingsNavigate r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State.Navigate(r.Section, r.SubPage, r.Sheet, r.SearchQuery))); }
    [On] public async Task GoBack(SettingsGoBack r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State.GoBack())); }
    [On] public Task ClearSearch(SettingsClearSearch r) { ArgumentNullException.ThrowIfNull(r); return UpdateAsync(State.Filter("")); }
    [On] public Task Filter(SettingsFilter r) { ArgumentNullException.ThrowIfNull(r); return UpdateAsync(State.Filter(r.Value?.Trim() ?? "")); }
    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });
    [On] public Task ReloadPreferences(SettingsReloadPreferences _) => RunAsync(Router.Appearance.ReloadPreferencesAsync(Turn, State));
    [On] public Task SavePreferences(SettingsSavePreferences r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Appearance.SavePreferencesAsync(Turn, State, r)); }
    [On] public Task ExportBrain(SettingsExportBrain _) => RunAsync(Router.Danger.ExportBrainAsync(Turn, State));
    [On] public Task ImportBrain(SettingsImportBrain r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Danger.ImportBrainAsync(Turn, State, r)); }
    [On] public Task StopIno(SettingsStopIno r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Danger.StopInoAsync(Turn, State, r)); }
    [On] public Task DismissStopIno(SettingsDismissStopIno _) => UpdateAsync(State with { General = State.General with { ConfirmingInoStop = false } });
    [On] public Task ResumeIno(SettingsResumeIno _) => RunAsync(Router.Danger.ResumeInoAsync(Turn, State));
    [On] public Task RefreshDevices(SettingsRefreshDevices _) => RunAsync(Router.Devices.RefreshAsync(Turn, State));
    [On] public Task SubmitPairing(SettingsSubmitPairing r) { ArgumentNullException.ThrowIfNull(r); return PairDevice(new SettingsPairDevice(DevicesSettingsDomain.FormField(r.Values, "server"), DevicesSettingsDomain.FormField(r.Values, "code"))); }
    [On] public Task LaunchBrowserPairing(SettingsLaunchBrowserPairing r) { ArgumentNullException.ThrowIfNull(r); var (n, o) = Router.Devices.LaunchBrowserPairing(Turn, State, r); return ApplyOutcomeAsync(n, o); }
    [On] public Task ToggleManualPairing(SettingsToggleManualPairing _) => ApplyOutcomeAsync(State with { Devices = State.Devices.ToggleManualPairing() }, new SettingsActionResult("Toggled manual pairing."));
    [On] public Task PairDevice(SettingsPairDevice r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.PairDeviceAsync(Turn, State, r)); }
    [On] public Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment _) => RunAsync(Router.Devices.ConfirmPendingEnrollmentAsync(Turn, State));
    [On] public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment _) { var (n, o) = Router.Devices.CancelPendingEnrollment(State); return ApplyOutcomeAsync(n, o); }
    [On] public Task DisconnectDevice(SettingsDisconnectDevice _) => RunAsync(Router.Devices.DisconnectDeviceAsync(Turn, State));
    [On] public Task MintEnrollmentCode(SettingsMintEnrollmentCode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.MintEnrollmentCodeAsync(Turn, State, r)); }
    [On] public Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RevokeEnrolledDeviceAsync(Turn, State, r)); }
    [On] public Task SetDeviceConsent(SettingsSetDeviceConsent r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.SetDeviceConsentAsync(Turn, State, r)); }
    [On] public Task UpdateGpuSharePolicy(SettingsUpdateGpuSharePolicy r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.UpdateGpuSharePolicyAsync(Turn, State, r)); }
    [On] public Task StartNvidiaPairPin(SettingsStartNvidiaPairPin r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.StartNvidiaPairPinAsync(Turn, State, r)); }
    [On] public Task CompleteNvidiaPairPin(SettingsCompleteNvidiaPairPin r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.CompleteNvidiaPairPinAsync(Turn, State, r)); }
    [On] public Task RemoveNvidiaPairNode(SettingsRemoveNvidiaPairNode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RemoveNvidiaPairNodeAsync(Turn, State, r)); }
    [On] public Task RevokeMeshPeer(SettingsRevokeMeshPeer r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RevokeMeshPeerAsync(Turn, State, r)); }
    [On] public Task CheckSystemUpdate(SettingsCheckSystemUpdate _) => RunAsync(Router.Devices.CheckSystemUpdateAsync(State));
    [On] public Task StageSystemUpdate(SettingsStageSystemUpdate _) => RunAsync(Router.Devices.StageSystemUpdateAsync(State));
    [On] public Task RebootIntoUpdate(SettingsRebootIntoUpdate _) => RunAsync(Router.Devices.RebootIntoUpdateAsync(State));
    [On] public Task RunSiliconSelfTest(SettingsRunSiliconSelfTest _) => RunAsync(Router.Devices.RunSiliconSelfTestAsync(State));
    [On] public Task GenerateSovereignMeshInvite(SettingsGenerateSovereignMeshInvite r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.GenerateSovereignMeshInviteAsync(Turn, State, r)); }
    [On] public Task AcceptSovereignMeshInvite(SettingsAcceptSovereignMeshInvite r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.AcceptSovereignMeshInviteAsync(Turn, State, r)); }
    [On] public Task ConfigureIntoChatCloudMode(SettingsConfigureIntoChatCloudMode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.ConfigureIntoChatCloudModeAsync(Turn, State, r)); }
    [On] public Task SyncIntoChatCloud(SettingsSyncIntoChatCloud r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.SyncIntoChatCloudAsync(Turn, State, r)); }
    [On] public Task UnlockPinVaultGui(SettingsUnlockPinVaultGui r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task MigratePinVaultLegacy(SettingsMigratePinVaultLegacy r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task RefreshConnections(SettingsRefreshConnections r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.RefreshConnectionsAsync(Turn, State, r)); }
    [On] public Task StartDeviceFlow(SettingsStartDeviceFlow r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.StartDeviceFlowAsync(Turn, State, r)); }
    [On] public Task CompleteDeviceFlow(SettingsCompleteDeviceFlow r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.CompleteDeviceFlowAsync(Turn, State, r)); }
    [On] public Task ProbeConnection(SettingsProbeConnection r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.ProbeConnectionAsync(Turn, State, r)); }
    [On] public Task DisconnectConnection(SettingsDisconnectConnection r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.DisconnectConnectionAsync(Turn, State, r)); }
    [On] public Task McpAdd(SettingsMcpAdd r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(ConnectionsConnectHelper.McpAddAsync(Router.Connections, Turn, State, r, Router.Connections.Commands, Router.Connections.SecretBinder)); }
    [On] public Task McpRemove(SettingsMcpRemove r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(ConnectionsConnectHelper.McpRemoveAsync(Router.Connections, Turn, State, r, Router.Connections.Commands)); }
    [On] public Task OnSetConflictPolicy(SettingsSetConflictPolicy r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task SetBudget(SettingsSetBudget r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Models.SetBudgetAsync(Turn, State, r)); }
    [On] public async Task OnInstallChanged(InstallChanged? c) { if (c is not null) { await Show(await Router.Models.HandleInstallChangedAsync(Turn, State)); } }
    [On] public Task SetVariable(SettingsSetVariable r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.SetVariableAsync(Turn, State, r)); }
    [On] public async Task MintFriendCode(SettingsMintFriendCode _) => await UpdateAsync(await Router.Workspace.MintFriendCodeAsync(Turn, State));
    [On] public async Task RedeemFriendCode(SettingsRedeemFriendCode r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.Workspace.RedeemFriendCodeAsync(Turn, State, r); if (rej is not null) { await RejectAsync(n, rej); } else { await UpdateAsync(n); } }
    [On] public async Task Unfriend(SettingsUnfriend r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.Workspace.UnfriendAsync(Turn, State, r); if (rej is not null) { await RejectAsync(n, rej); } else { await UpdateAsync(n); } }
    [On] public Task LookupHandle(SettingsLookupHandle r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.LookupHandleAsync(Turn, State, r)); }
    [On] public Task SetFriendPermission(SettingsSetFriendPermission r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.SetFriendPermissionAsync(Turn, State, r)); }
    [On] public async Task ApplyAppSetting(SettingsAppSettingApply a) { ArgumentNullException.ThrowIfNull(a); if (await Router.Apps.ApplyAppSettingAsync(Turn, State, a.App, new AppSettingChange(a.RowId, a.On)) is { } n) { await UpdateAsync(n); } }
    [On] public Task AppFilter(SettingsAppFilter f) { ArgumentNullException.ThrowIfNull(f); return Show(State with { Apps = State.Apps with { ToolQuery = f.Value?.Trim() ?? "" } }); }
    [On] public Task AppToggleSchema(SettingsAppToggleSchema t) { ArgumentNullException.ThrowIfNull(t); return Show(State with { Apps = State.Apps.ToggleOpenSchema(t.RowId) }); }
    [On] public async Task MemorySearch(SettingsMemorySearch s) { ArgumentNullException.ThrowIfNull(s); await Show(await Router.Apps.MemorySearchAsync(Turn, State, s.Value)); }
    [On] public Task MemorySetScope(SettingsMemorySetScope s) { ArgumentNullException.ThrowIfNull(s); return Show(State with { Apps = State.Apps.SetMemoryScope(s.Scope) }); }
    [On] public Task MemoryBeginEdit(SettingsMemoryBeginEdit e) { ArgumentNullException.ThrowIfNull(e); return Show(State with { Apps = State.Apps.ToggleMemoryEdit(e.ItemId) }); }
    [On] public Task MemoryCancelEdit(SettingsMemoryCancelEdit _) => Show(State with { Apps = State.Apps with { MemoryEditingId = null, Error = null } });
    [On] public Task MemoryClearExport(SettingsMemoryClearExport _) => Show(State with { Apps = State.Apps with { MemoryExportJson = null } });
    [On] public Task MemoryClearInput(SettingsMemoryClearInput i) { ArgumentNullException.ThrowIfNull(i); return Show(State with { Apps = State.Apps with { MemoryClearConfirmation = i.Value ?? "" } }); }
    [On] public Task MemorySaveRule(SettingsMemorySaveRule r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemorySaveRuleAsync(Turn, State, r)); }
    [On] public Task MemorySaveFact(SettingsMemorySaveFact r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemorySaveFactAsync(Turn, State, r)); }
    [On] public Task MemoryDelete(SettingsMemoryDelete r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemoryDeleteAsync(Turn, State, r)); }
    [On] public Task MemoryUndoDelete(SettingsMemoryUndoDelete _) => RunAsync(Router.Apps.MemoryUndoDeleteAsync(Turn, State));
    [On] public Task MemoryExport(SettingsMemoryExport _) => RunAsync(Router.Apps.MemoryExportAsync(Turn, State));
    [On] public Task MemoryBulkClear(SettingsMemoryBulkClear r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemoryBulkClearAsync(Turn, State, r)); }
    [On] public async Task OnSetAppearance(SettingsSetAppearance r) { ArgumentNullException.ThrowIfNull(r); if (await Router.Appearance.ApplyAppearanceAsync(Turn, r)) { await UpdateAsync((await SyncAsync(State)) with { Status = "Appearance updated." }); } }
    [On] public Task OnSetToggle(SettingsSetToggle r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task OnInlineSave(SettingsInlineSave r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task OnSubmitForm(SettingsSubmitForm r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public Task OnSubmitSheet(SettingsSubmitSheet r) { ArgumentNullException.ThrowIfNull(r); return DispatchCommandAsync(r); }
    [On] public async Task OnToggled(Toggled t) { ArgumentNullException.ThrowIfNull(t); if (await Router.HandleToggledAsync(Turn, State, SignalChild ?? "", t.IsOn) is { } n) { await Show(n); } }

    [On]
    public async Task OnSelectionChanged(SelectionChanged c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var k = SignalChild;
        if (k is SettingsControls.ThemeMode or SettingsControls.Language or SettingsControls.TimeZoneChoice or SettingsControls.DateFormatChoice or SettingsControls.StylePreset or SettingsControls.BarLayout)
        {
            if (AppearanceDomain.BuildSelectionSave(State.General, k, c.Id) is { } s) { await SavePreferences(s); }
            return;
        }
        if (string.Equals(k, SettingsControls.MemoryScope, StringComparison.Ordinal)) { await MemorySetScope(new SettingsMemorySetScope(c.Id)); return; }
        var (n, rej) = await Router.Models.HandleSelectionChangedAsync(Turn, State, k, c.Id);
        if (rej is not null) { await RejectAsync(rej); } else if (n is not null) { await Show(n); }
    }

    [On]
    public async Task OnSubmitted(Submitted s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var f = SignalChild;
        if (f is SettingsControls.GitHubPat or SettingsControls.MunclyConnect or SettingsControls.McpAddForm)
        {
            await RunAsync(ConnectionsConnectHelper.HandleSubmittedAsync(Router.Connections, Turn, State, f, s, Router.Connections.Commands, Router.Connections.SecretBinder));
        }
        else if (f == SettingsControls.InferenceNodeAddForm)
        {
            await RunAsync(Router.Models.ConnectInferenceNodeAsync(Turn, State, s));
        }
        else if (f == SettingsControls.ApiKeys || SettingsControls.IsProviderKeyFormKey(f))
        {
            await Show(await Router.Models.SealApiKeysAsync(Turn, State, s.SecretRefs));
        }
    }
}
