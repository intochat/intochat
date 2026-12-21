using System.Globalization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

internal interface ISettingsCommandHandler
{
    Task<SettingsCommandOutcome> HandleAsync(SettingsTurn turn, SettingsAppState state, Signal command);
}

internal sealed record SettingsCommandOutcome(SettingsAppState? Next = null, SettingsActionResult? Action = null, Rejected? Rejection = null, bool ForceShow = false);

internal sealed class DelegateSettingsCommandHandler<TSignal>(Func<SettingsTurn, SettingsAppState, TSignal, Task<SettingsCommandOutcome>> handler)
    : ISettingsCommandHandler where TSignal : Signal
{
    public Task<SettingsCommandOutcome> HandleAsync(SettingsTurn turn, SettingsAppState state, Signal command)
        => handler(turn, state, (TSignal)command);
}

internal sealed class SettingsCommandRouter
{
    public AppearanceDomain Appearance { get; }
    public DevicesSettingsDomain Devices { get; }
    public ConnectionsSettingsDomain Connections { get; }
    public ModelsSettingsDomain Models { get; }
    public WorkspaceSettingsDomain Workspace { get; }
    public AppsSettingsDomain Apps { get; }
    public DangerDomain Danger { get; } = new();
    public IHostHardwareStatusPort? HostPort { get; }
    public Dictionary<Type, ISettingsCommandHandler> Handlers { get; }

    public SettingsCommandRouter(
        AppearanceDomain appearance,
        DevicesSettingsDomain devices,
        ConnectionsSettingsDomain connections,
        ModelsSettingsDomain models,
        WorkspaceSettingsDomain workspace,
        AppsSettingsDomain apps,
        IHostHardwareStatusPort? hostPort)
    {
        Appearance = appearance;
        Devices = devices;
        Connections = connections;
        Models = models;
        Workspace = workspace;
        Apps = apps;
        HostPort = hostPort;
        Handlers = BuildHandlers();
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

    private Dictionary<Type, ISettingsCommandHandler> BuildHandlers() => new()
    {
        [typeof(SettingsSetConflictPolicy)] = On<SettingsSetConflictPolicy>((t, s, r) => WrapRejection(HandleSetConflictPolicyAsync(t, s, r))),
        [typeof(SettingsUnlockPinVaultGui)] = On<SettingsUnlockPinVaultGui>(async (t, s, r) => new(await HandleUnlockPinVaultGuiAsync(t, s, r))),
        [typeof(SettingsMigratePinVaultLegacy)] = On<SettingsMigratePinVaultLegacy>(async (t, s, r) => new(await HandleMigratePinVaultLegacyAsync(t, s, r))),
        [typeof(SettingsSetToggle)] = On<SettingsSetToggle>(async (t, s, r) => new(await HandleSetToggleAsync(t, s, r), ForceShow: true)),
        [typeof(SettingsInlineSave)] = On<SettingsInlineSave>(HandleInlineSaveAsync),
        [typeof(SettingsSubmitForm)] = On<SettingsSubmitForm>(HandleSubmitFormAsync),
        [typeof(SettingsSubmitSheet)] = On<SettingsSubmitSheet>((t, s, r) => WrapRejection(SettingsSheetSubmitter.SubmitAsync(this, t, s, r))),
    };

    private static ISettingsCommandHandler On<TSignal>(Func<SettingsTurn, SettingsAppState, TSignal, Task<SettingsCommandOutcome>> fn) where TSignal : Signal
        => new DelegateSettingsCommandHandler<TSignal>(fn);

    private static async Task<SettingsCommandOutcome> WrapRejection(Task<(SettingsAppState Next, Rejected? Rejection)> task)
    {
        var (next, rej) = await task;
        return new SettingsCommandOutcome(next, Rejection: rej);
    }

    public async Task<SettingsAppState> SyncActiveSectionAsync(SettingsTurn turn, SettingsAppState current, SettingsAppState next, bool resolveAutomaticModel = false)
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
            "general" => next with { General = WithAppearancePreview(await Appearance.HydrateAsync(turn, next.General, user), appearance, turn.Time.GetUtcNow()) },
            "connections" => next with { Connections = await Connections.HydrateAsync(turn, next.Connections, managed), Devices = await Devices.HydrateAsync(turn, next.Devices, user) },
            "models" => await HydrateModelsAndVaultAsync(turn, next, normalized, next.SubPage, user, resolveAutomaticModel),
            _ => next with { Workspace = await Workspace.HydrateAsync(turn, next.Workspace, normalized, user) },
        };
    }

    public async Task<(SettingsAppState Next, Rejected? Rejection)> HandleSetConflictPolicyAsync(SettingsTurn turn, SettingsAppState state, SettingsSetConflictPolicy request)
    {
        var policy = (request.Policy ?? "").Trim().ToLowerInvariant();
        if (policy is not ("fail" or "rename" or "overwrite"))
        {
            return (state, new Rejected("set-conflict-policy", ["invalid_conflict_policy"], ["Conflict policy must be 'fail', 'rename', or 'overwrite'."]));
        }

        await turn.UserSettings.SetVariable("files.conflict-policy", policy);
        return (state with { Sheet = null, Status = $"Saved file conflict policy: {policy}." }, null);
    }

    private async Task<SettingsAppState> HandleUnlockPinVaultGuiAsync(SettingsTurn turn, SettingsAppState state, SettingsUnlockPinVaultGui request)
    {
        if (HostPort is not { IsPinVaultConfigured: true }) { return state with { Status = "Credential vault is not configured on this device." }; }
        var summary = await HostPort.UnlockPinVaultWithGuiAsync(request.EntryName);
        return (await SyncActiveSectionAsync(turn, state, state)) with { Status = summary };
    }

    private async Task<SettingsAppState> HandleMigratePinVaultLegacyAsync(SettingsTurn turn, SettingsAppState state, SettingsMigratePinVaultLegacy request)
    {
        if (HostPort is not { IsPinVaultConfigured: true }) { return state with { Status = "Credential vault is not configured on this device." }; }
        var summary = await HostPort.MigratePinVaultLegacyAsync(request.EntryName);
        return (await SyncActiveSectionAsync(turn, state, state)) with { Status = summary };
    }

    private async Task<SettingsAppState?> HandleSetToggleAsync(SettingsTurn turn, SettingsAppState state, SettingsSetToggle request) => request.Key switch
    {
        SettingsControls.WebhooksTunnel => await Connections.HandleWebhooksTunnelToggledAsync(turn, state, request.IsOn),
        _ when SettingsControls.DesktopToggleKeys.Contains(request.Key, StringComparer.Ordinal) => await Appearance.HandleToggledAsync(turn, state, request.Key, request.IsOn),
        _ => null,
    };

    public async Task<SettingsAppState?> HandleToggledAsync(SettingsTurn turn, SettingsAppState state, string key, bool isOn)
        => string.Equals(key, DangerSection.CancelInoFlowsKey, StringComparison.Ordinal)
            ? Danger.HandleToggled(state, key, isOn)
            : SettingsControls.NotificationToggleKeys.Contains(key, StringComparer.Ordinal)
                ? await Workspace.HandleToggledAsync(turn, state, key, isOn)
                : null;

    private async Task<SettingsCommandOutcome> HandleInlineSaveAsync(SettingsTurn turn, SettingsAppState state, SettingsInlineSave request)
    {
        var val = request.Value?.Trim() ?? string.Empty;
        switch (request.Field)
        {
            case "display-name": return WrapOutcome(await Appearance.SavePreferencesAsync(turn, state, new SettingsSavePreferences(DisplayName: val)));
            case "searxng-url": var (sn, sr) = await Models.SetSearxngUrlAsync(turn, state, val); return new(sn, Rejection: sr, ForceShow: true);
            case "install-model": return new(await Models.InstallModelAsync(turn, state, string.IsNullOrWhiteSpace(val) ? null : val), ForceShow: true);
            case "pause-model": return new(await Models.PauseModelAsync(turn, state, string.IsNullOrWhiteSpace(val) ? null : val), ForceShow: true);
            case "resume-model": return new(await Models.ResumeModelAsync(turn, state, string.IsNullOrWhiteSpace(val) ? null : val), ForceShow: true);
            case "cancel-model": return new(await Models.CancelModelAsync(turn, state, string.IsNullOrWhiteSpace(val) ? null : val), ForceShow: true);
            case var f when f.StartsWith("bind-role:", StringComparison.Ordinal):
                var (bn, br) = await Models.BindModelRoleAsync(turn, state, f["bind-role:".Length..], val);
                return new(bn, Rejection: br, ForceShow: true);
            case "friend-handle": return WrapOutcome(await Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(val)));
            case "friend-redeem": var (fn, fr) = await Workspace.RedeemFriendCodeAsync(turn, state, new SettingsRedeemFriendCode(val)); return new(fn, Rejection: fr);
            case "ollama-endpoint": var (on, or) = await SettingsSheetSubmitter.SubmitAsync(this, turn, state, new SettingsSubmitSheet("ollama-config", new Dictionary<string, string> { ["endpoint"] = val })); return new(on, Rejection: or);
            case "sovereign-mesh-invite": return WrapOutcome(await Devices.AcceptSovereignMeshInviteAsync(turn, state, new SettingsAcceptSovereignMeshInvite(val)));
            default: return new();
        }
    }

    private async Task<SettingsCommandOutcome> HandleSubmitFormAsync(SettingsTurn turn, SettingsAppState state, SettingsSubmitForm request)
    {
        string Val(string f) => request.Values is not null && request.Values.TryGetValue(f, out var v) ? v?.Trim() ?? "" : "";
        int IntVal(string f, int fallback) => int.TryParse(Val(f), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? Math.Clamp(p, 1, 10) : fallback;
        switch (request.Form)
        {
            case SettingsControls.InstallModel: return new(await Models.InstallModelAsync(turn, state, Val("model") is { Length: > 0 } m ? m : null), ForceShow: true);
            case SettingsControls.SearxngUrl: var (sn, sr) = await Models.SetSearxngUrlAsync(turn, state, Val("url")); return new(sn, Rejection: sr, ForceShow: true);
            case SettingsControls.FriendHandle: return WrapOutcome(await Workspace.LookupHandleAsync(turn, state, new SettingsLookupHandle(Val("handle"))));
            case SettingsControls.FriendRedeem: var (fn, fr) = await Workspace.RedeemFriendCodeAsync(turn, state, new SettingsRedeemFriendCode(Val("code"))); return new(fn, Rejection: fr);
            case SettingsControls.MemoryAddRuleForm or SettingsControls.MemoryAddFactForm or SettingsControls.MemoryEditItemForm:
                return await Apps.HandleMemorySubmittedAsync(turn, state, request.Form, Val, IntVal) is { } mem ? WrapOutcome(mem) : new();
            default: return new();
        }
    }

    private static SettingsCommandOutcome WrapOutcome((SettingsAppState Next, SettingsActionResult Outcome) result)
        => new(result.Next, result.Outcome);

    private async Task<SettingsAppState> HydrateModelsAndVaultAsync(
        SettingsTurn turn, SettingsAppState next, string normalized, string? subPage, UserSettingsState? user, bool resolveAutomaticModel)
    {
        var hydratedModels = await Models.HydrateAsync(turn, next.Models, normalized, subPage, user, resolveAutomaticModel);
        var pinVault = next.PinVaultSnapshot;
        if (HostPort is { IsPinVaultConfigured: true } && normalized is VaultSection.SectionId or "keys")
        {
            try { pinVault = await HostPort.ReadPinVaultStatusAsync(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Optional PinVault status read failed."); }
        }

        return next with { Models = hydratedModels, PinVaultSnapshot = pinVault };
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

    private static GeneralAppearanceState WithAppearancePreview(GeneralAppearanceState general, AppearanceSettings? appearance, DateTimeOffset now)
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
