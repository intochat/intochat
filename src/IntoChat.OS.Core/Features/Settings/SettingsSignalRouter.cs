using System.Globalization;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

/// <summary>Routes SettingsApp signals and lazy section hydration across the bounded section domains.</summary>
internal sealed class SettingsSignalRouter
{
    public AppearanceDomain Appearance { get; }
    public DevicesSettingsDomain Devices { get; }
    public ConnectionsSettingsDomain Connections { get; }
    public ModelsSettingsDomain Models { get; }
    public WorkspaceSettingsDomain Workspace { get; }
    public AppsSettingsDomain Apps { get; }
    public DangerDomain Danger { get; } = new();
    public PinVaultStatusReader? PinVaultReader { get; }
    public PinVaultProvisioner? PinVaultProvisioner { get; }

    public SettingsSignalRouter(
        AppearanceDomain appearance,
        DevicesSettingsDomain devices,
        ConnectionsSettingsDomain connections,
        ModelsSettingsDomain models,
        WorkspaceSettingsDomain workspace,
        AppsSettingsDomain apps,
        PinVaultStatusReader? pinVaultReader,
        PinVaultProvisioner? pinVaultProvisioner)
    {
        Appearance = appearance;
        Devices = devices;
        Connections = connections;
        Models = models;
        Workspace = workspace;
        Apps = apps;
        PinVaultReader = pinVaultReader;
        PinVaultProvisioner = pinVaultProvisioner;
    }

    public static string SubScreenOf(string section, string? subPage) => SettingsSearchIndex.NormalizeSection(section) switch
    {
        "devices" => "devices",
        "general" when string.Equals(subPage, "devices", StringComparison.OrdinalIgnoreCase) => "devices",
        "general" or "desktop" or "danger" => "general",
        "connections" or "files" => "connections",
        "models" or "billing" or "keys" or VaultSection.SectionId => "models",
        "apps" => "apps",
        _ => "workspace",
    };

    public static (string? Section, string? SubPage) SplitSectionPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return (raw, null); }
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        return slash <= 0 ? (raw, null) : (raw[..slash], raw[(slash + 1)..].Trim() is { Length: > 0 } page ? page : null);
    }

    public async Task<SettingsAppState> SyncActiveSectionAsync(
        SettingsTurn turn,
        SettingsAppState current,
        SettingsAppState next,
        bool resolveAutomaticModel = false)
    {
        var normalized = SettingsSearchIndex.NormalizeSection(next.Section);
        var target = SubScreenOf(normalized, next.SubPage);
        if (target == "apps") { return await Apps.HydrateAsync(turn, next, current.SubPage, next.SubPage); }

        var user = await turn.TryReadUserSettingsAsync();
        var appearance = user is null ? null : await ResolveAppearanceAsync(turn, user);
        var managed = SettingsRules.ManagedControls(user?.Variables);
        return target switch
        {
            "devices" => next with { Devices = await Devices.HydrateAsync(turn, next.Devices, user) },
            "general" => next with
            {
                General = WithAppearancePreview(
                    await Appearance.HydrateAsync(turn, next.General, user),
                    appearance,
                    turn.Time.GetUtcNow()),
            },
            "connections" => next with
            {
                Connections = await Connections.HydrateAsync(turn, next.Connections, managed),
                Devices = await Devices.HydrateAsync(turn, next.Devices, user),
            },
            "models" => await HydrateModelsAndVaultAsync(turn, next, normalized, next.SubPage, user, resolveAutomaticModel),
            _ => next with { Workspace = await Workspace.HydrateAsync(turn, next.Workspace, normalized, user) },
        };
    }

    public async Task<(SettingsAppState Next, Rejected? Rejection)> HandleSetConflictPolicyAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSetConflictPolicy request)
    {
        var policy = (request.Policy ?? "").Trim().ToLowerInvariant();
        if (policy is not ("fail" or "rename" or "overwrite"))
        {
            return (state, new Rejected("set-conflict-policy", ["invalid_conflict_policy"], ["Conflict policy must be 'fail', 'rename', or 'overwrite'."]));
        }

        await turn.UserSettings.SetVariable("files.conflict-policy", policy);
        return (state with { Sheet = null, Status = $"Saved file conflict policy: {policy}." }, null);
    }

    public async Task<SettingsAppState> HandleUnlockPinVaultGuiAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsUnlockPinVaultGui request)
    {
        if (PinVaultProvisioner is null)
        {
            return state with { Status = "Credential vault is not configured on this device." };
        }

        var result = await PinVaultProvisioner.UnlockWithGuiAsync(request.EntryName);
        var refreshed = await SyncActiveSectionAsync(turn, state, state);
        return refreshed with { Status = result.Summary };
    }

    public async Task<SettingsAppState> HandleMigratePinVaultLegacyAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsMigratePinVaultLegacy request)
    {
        if (PinVaultProvisioner is null)
        {
            return state with { Status = "Credential vault is not configured on this device." };
        }

        var result = await PinVaultProvisioner.MigrateLegacyEntriesAsync(request.EntryName);
        var refreshed = await SyncActiveSectionAsync(turn, state, state);
        return refreshed with { Status = result.Summary };
    }

    public async Task<SettingsAppState?> HandleSetToggleAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSetToggle request) => request.Key switch
    {
        SettingsControls.WebhooksTunnel => await Connections.HandleWebhooksTunnelToggledAsync(turn, state, request.IsOn),
        _ when SettingsControls.DesktopToggleKeys.Contains(request.Key, StringComparer.Ordinal) => await Appearance.HandleToggledAsync(turn, state, request.Key, request.IsOn),
        _ => null,
    };

    public async Task<SettingsAppState?> HandleToggledAsync(
        SettingsTurn turn,
        SettingsAppState state,
        string key,
        bool isOn) => string.Equals(key, DangerSection.CancelInoFlowsKey, StringComparison.Ordinal)
        ? Danger.HandleToggled(state, key, isOn)
        : SettingsControls.NotificationToggleKeys.Contains(key, StringComparer.Ordinal)
            ? await Workspace.HandleToggledAsync(turn, state, key, isOn)
            : null;

    public async Task<(SettingsAppState? Next, SettingsActionResult? Outcome, Rejected? Rejection)> HandleInlineSaveAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsInlineSave request)
    {
        var val = request.Value?.Trim() ?? string.Empty;
        switch (request.Field)
        {
            case "display-name":
            {
                var (next, outcome) = await Appearance.SavePreferencesAsync(turn, state, new SettingsSavePreferences(DisplayName: val));
                return (next, outcome, null);
            }
            case "searxng-url":
            {
                var (searxNext, searxRej) = await Models.SetSearxngUrlAsync(turn, state, val);
                return (searxNext, null, searxRej);
            }
            case "install-model":
                return (await Models.InstallModelAsync(turn, state, string.IsNullOrWhiteSpace(val) ? null : val), null, null);
            case "friend-handle":
            {
                var (next, outcome) = await Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(val));
                return (next, outcome, null);
            }
            case "friend-redeem":
            {
                var (next, rej) = await Workspace.RedeemFriendCodeAsync(turn, state, new SettingsRedeemFriendCode(val));
                return (next, null, rej);
            }
            case "ollama-endpoint":
            {
                var (next, rej) = await HandleSubmitSheetAsync(turn, state, new SettingsSubmitSheet("ollama-config", new Dictionary<string, string> { ["endpoint"] = val }));
                return (next, null, rej);
            }
            case "sovereign-mesh-invite":
            {
                var (next, outcome) = await Devices.AcceptSovereignMeshInviteAsync(turn, state, new SettingsAcceptSovereignMeshInvite(val));
                return (next, outcome, null);
            }
            default:
                return (null, null, null);
        }
    }

    public async Task<(SettingsAppState? Next, SettingsActionResult? Outcome, Rejected? Rejection)> HandleSubmitFormAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSubmitForm request)
    {
        string? ValOrNull(string f) => request.Values is not null && request.Values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        string Val(string f) => request.Values is not null && request.Values.TryGetValue(f, out var v) ? v?.Trim() ?? "" : "";
        int IntVal(string f, int fallback) => int.TryParse(Val(f), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, 1, 10) : fallback;

        switch (request.Form)
        {
            case SettingsControls.InstallModel:
                return (await Models.InstallModelAsync(turn, state, ValOrNull("model")), null, null);
            case SettingsControls.SearxngUrl:
            {
                var (searxNext, searxRej) = await Models.SetSearxngUrlAsync(turn, state, Val("url"));
                return (searxNext, null, searxRej);
            }
            case SettingsControls.FriendHandle:
            {
                var (next, outcome) = await Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(Val("handle")));
                return (next, outcome, null);
            }
            case SettingsControls.FriendRedeem:
            {
                var (next, rej) = await Workspace.RedeemFriendCodeAsync(turn, state, new SettingsRedeemFriendCode(Val("code")));
                return (next, null, rej);
            }
            case SettingsControls.MemoryAddRuleForm or SettingsControls.MemoryAddFactForm or SettingsControls.MemoryEditItemForm:
            {
                if (await Apps.HandleMemorySubmittedAsync(turn, state, request.Form, Val, IntVal) is { } memResult)
                {
                    return (memResult.Next, memResult.Outcome, null);
                }

                return (null, null, null);
            }
            default:
                return (null, null, null);
        }
    }

    public async Task<(SettingsAppState Next, Rejected? Rejection)> HandleSubmitSheetAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSubmitSheet request)
    {
        var sheet = string.IsNullOrWhiteSpace(request.Sheet) ? (state.Sheet ?? "") : request.Sheet.Trim();
        string Val(string key) => request.Values is not null && request.Values.TryGetValue(key, out var v) ? v?.Trim() ?? "" : "";

        switch (sheet)
        {
            case "install-link":
            {
                var link = Val("link");
                if (Decision.Check("install-link", SettingsRules.InstallLinkUrlRule(link)) is { } refusedLink) { return (state, refusedLink.Rejection); }
                await turn.UserSettings.SetVariable("apps.last-install-link", link);
                return (state with { Sheet = null, Status = $"Inspecting Smart App manifest from {link}." }, null);
            }
            case "ollama-config":
            {
                var endpoint = Val("endpoint");
                if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                {
                    return (state, new Rejected("ollama-config", ["invalid_endpoint"], ["Local server endpoint must be an absolute http or https URL."]));
                }

                if (turn.BrainId is { Value.Length: > 0 } nodeBrain)
                {
                    try
                    {
                        await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(nodeBrain, "local-ollama"))
                            .ConfigureNode(new InferenceNodeConfig(endpoint, "Local Ollama / OpenAI Server", InferenceNodeKind.LocalServer));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        turn.Log.LogDebug(ex, "ConfigureNode optional when TestOS does not register IInferenceConnection.");
                    }
                }

                if (SettingsControls.TryNormalizeReasoningEffort(Val("reasoningEffort")) is { } effort)
                {
                    await turn.UserSettings.SetVariable(SettingsControls.ReasoningEffortVariable, effort);
                }

                return ((await SyncActiveSectionAsync(turn, state, state)) with { Sheet = null, Status = $"Saved local model endpoint {endpoint}." }, null);
            }
            case "invite":
            {
                var handle = Val("handle");
                if (string.IsNullOrWhiteSpace(handle)) { return (state, new Rejected("invite-teammate", ["handle_required"], ["Enter a teammate @handle to invite."])); }
                if (!string.IsNullOrWhiteSpace(Val("role"))) { await turn.UserSettings.SetVariable("team.last-invite-role", Val("role")); }
                var (teamState, _) = await Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(handle));
                return (teamState with { Section = "team", Sheet = null, Status = $"Looked up {handle} for invite." }, null);
            }
            case "export-archive":
            {
                if (string.IsNullOrWhiteSpace(Val("archiveJson")))
                {
                    var (exportedState, exportResult) = await Danger.ExportBrainAsync(turn, state);
                    return (exportedState with { Section = "danger", Sheet = null, Status = exportResult.Status }, null);
                }

                var (importedState, importResult) = await Danger.ImportBrainAsync(turn, state, new SettingsImportBrain(Val("archiveJson")));
                if (importResult.Rejection is { } rejectedImport) { return (importedState, rejectedImport); }
                return (importedState with { Section = "danger", Sheet = null, Status = importResult.Status }, null);
            }
            case "confirm-delete":
            {
                if (Decision.Check("confirm-delete", SettingsRules.SheetResetConfirmationRule(Val("confirmation"))) is { } refusedReset) { return (state, refusedReset.Rejection); }
                var afterStop = state;
                try { (afterStop, _) = await Danger.StopInoAsync(turn, state, new SettingsStopIno(CancelFlows: true, Confirmed: true)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Security posture stop optional during brain reset confirmation."); }
                return (afterStop with { Sheet = null, Status = "Brain reset confirmed." }, null);
            }
            case "conflict":
                return await HandleSetConflictPolicyAsync(turn, state, new SettingsSetConflictPolicy(Val("policy")));
            default:
                if (!string.IsNullOrWhiteSpace(sheet) && !string.IsNullOrWhiteSpace(Val("value")))
                {
                    await turn.UserSettings.SetVariable($"settings.sheet.{SettingsControls.SheetFormKey(sheet)}", Val("value"));
                }

                return (state with { Sheet = null, Status = $"Applied {sheet} configuration." }, null);
        }
    }

    private async Task<SettingsAppState> HydrateModelsAndVaultAsync(
        SettingsTurn turn,
        SettingsAppState next,
        string normalized,
        string? subPage,
        UserSettingsState? user,
        bool resolveAutomaticModel)
    {
        var hydratedModels = await Models.HydrateAsync(turn, next.Models, normalized, subPage, user, resolveAutomaticModel);
        var pinVaultSnapshot = next.PinVaultSnapshot;
        if (PinVaultReader is not null && normalized is VaultSection.SectionId or "keys")
        {
            try { pinVaultSnapshot = await PinVaultReader.ReadAsync(CancellationToken.None, forceRefresh: true); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "Optional PinVault status read failed during Settings vault hydration.");
            }
        }

        return next with { Models = hydratedModels, PinVaultSnapshot = pinVaultSnapshot };
    }

    private static async Task<AppearanceSettings?> ResolveAppearanceAsync(SettingsTurn turn, UserSettingsState user)
    {
        if (turn.OptionalAppearance is { } resolver)
        {
            try { return await resolver.Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IAppearanceSettings optional; projecting from os.settings."); }
        }

        return AppearanceSettingsMapping.From(user);
    }

    private static GeneralAppearanceState WithAppearancePreview(
        GeneralAppearanceState general,
        AppearanceSettings? appearance,
        DateTimeOffset now)
    {
        if (appearance is null) { return general; }
        var format = new UiFormat(appearance);
        return general with
        {
            ThemeMode = AppearanceSettingsMapping.Id(appearance.Mode),
            StylePreset = AppearanceSettingsMapping.Id(appearance.Preset),
            DesktopTone = AppearanceSettingsMapping.Id(appearance.Tone),
            Language = appearance.Language,
            TimeZone = appearance.TimeZone,
            DateFormat = appearance.DateFormat,
            DatePreview = format.Date(now),
            TimePreview = format.Time(now),
            TimeZoneLabel = format.TimeZoneLabel,
            LanguageNote = UiFormat.LanguageNote,
            Accent = appearance.Accent,
            Density = appearance.Density,
            Radius = appearance.Radius,
            Motion = appearance.Motion,
        };
    }
}
