using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Fields;

/// <summary>
/// Server-side control keys and builders for Settings. Every control is a genuine DigitalBrain.UI widget neuron.
/// The form builders live beside this file; both halves are one type.
/// </summary>
internal static partial class SettingsControls
{
    public const string ManagedVariable = "SETTINGS_MANAGED";

    public const string AllowClientCodeSandbox = ClientComputeConsentPolicy.SettingsToggleKey;
    public const string AllowWindowsFolderGateway = ClientComputeConsentPolicy.AllowWindowsFolderGatewayToggleKey;
    public const string AllowConsole = ClientComputeConsentPolicy.AllowConsoleToggleKey;
    public const string AllowConnectedEngineering = ClientComputeConsentPolicy.AllowConnectedEngineeringToggleKey;
    public const string AllowLanMobile = "allow-lan-mobile";
    public const string AllowLanMobileVariableKey = "settings.toggle." + AllowLanMobile;

    public static readonly string[] DesktopToggleKeys = ["bar-notifications", "bar-compute", "bar-clock"];
    public static readonly string[] NotificationToggleKeys = ["notify-approvals", "notify-jobs", "notify-connections", "quiet-hours"];

    public const string ThemeMode = "theme-mode";
    public const string StylePreset = "style-preset";
    public const string BarLayout = "bar-layout";
    public const string Search = "search";
    public const string Language = "language";
    public const string TimeZoneChoice = "time-zone";
    public const string DateFormatChoice = "date-format";
    public const string InstallModel = "install-model";
    public const string WebSearchProvider = "web-search-provider";
    public const string SearxngUrl = "web-searxng-url";
    public const string McpAddForm = "mcp-add";
    public const string ApiKeys = "api-keys";
    public const string GitHubPat = "github-pat";
    // The owner's switch for a public tunnel to this machine's hooks listener (TunnelSwitch).
    public const string WebhooksTunnel = "webhooks-tunnel";
    public const string PairDevice = "pair-device";
    public const string MunclyConnect = "muncly-connect";
    public const string FriendHandle = "friend-handle";
    public const string FriendRedeem = "friend-redeem";
    public const string ReasoningEffort = "reasoning-effort";
    public const string VoicePersona = "voice-persona";
    public const string AiStackPreset = "ai-stack-preset";
    public const string MemoryScope = "memory-scope";
    public const string MemoryAddRuleForm = "memory-add-rule";
    public const string MemoryAddFactForm = "memory-add-fact";
    public const string MemoryEditItemForm = "memory-edit-item";
    public const string WebSearchProviderVariable = "web.search.provider";
    public const string WebSearxngUrlVariable = "web.search.searxng-url";
    public const string ReasoningEffortVariable = "ai.reasoning.effort";
    public const string VoicePersonaVariable = "ai.voice.persona";
    public const string AiStackPresetVariable = "ai.stack.preset";

    public const string PresetCustom = "custom";
    public const string PresetDevDual = "dev-dual";
    public const string PresetOpenAiCost = "openai-cost";
    public const string PresetChineseCost = "chinese-cost";

    private static readonly string[] SupportedAiStackPresets =
    [
        PresetCustom,
        PresetDevDual,
        PresetOpenAiCost,
        PresetChineseCost,
    ];

    private static readonly string[] SupportedReasoningEfforts = ["default", "none", "low", "medium", "high"];

    private static readonly string[] SupportedVoicePersonas =
    [
        "default", "Heart", "Bella", "Emma", "Nova", "Fenrir", "George", "Daniel", "Michael",
        "F1", "F2", "M1", "M2",
        "marin", "cedar", "coral", "sage", "alloy", "verse",
        "Kore", "Puck", "Aoede", "Charon",
    ];

    public static string RoleKey(ModelRole role) => $"role-{role.ToString().ToLowerInvariant()}";

    public static ModelRole? RoleOf(string? key)
        => string.IsNullOrEmpty(key) ? null : Enum.GetValues<ModelRole>().Cast<ModelRole?>().FirstOrDefault(r => string.Equals(RoleKey(r!.Value), key, StringComparison.Ordinal));

    private static string? Var(ModelsBillingSettingsState state, string key)
        => (state.Variables ?? []).FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.Ordinal))?.Value;

    public static string ResolveReasoningEffort(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryNormalizeReasoningEffort(Var(state, ReasoningEffortVariable)) ?? TryNormalizeReasoningEffort(state.ReasoningEffort) ?? "default";
    }

    public static string? TryNormalizeReasoningEffort(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && SupportedReasoningEfforts.Contains(raw.Trim().ToLowerInvariant(), StringComparer.Ordinal) ? raw.Trim().ToLowerInvariant() : null;

    public static string ResolveVoicePersona(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryNormalizeVoicePersona(Var(state, VoicePersonaVariable)) ?? TryNormalizeVoicePersona(state.VoicePersona) ?? "default";
    }

    public static string? TryNormalizeVoicePersona(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? null : SupportedVoicePersonas.FirstOrDefault(p => string.Equals(p, raw.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string ResolveAiStackPreset(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryNormalizeAiStackPreset(Var(state, AiStackPresetVariable)) ?? PresetCustom;
    }

    public static string? TryNormalizeAiStackPreset(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && SupportedAiStackPresets.Contains(raw.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            ? raw.Trim().ToLowerInvariant()
            : null;

    public static string ResolveWebSearchProvider(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryNormalizeSearchProvider(Var(state, WebSearchProviderVariable)) ?? TryNormalizeSearchProvider(state.WebSearchProvider) ?? nameof(SearchProvider.Off);
    }

    public static string? TryNormalizeSearchProvider(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<SearchProvider>(raw.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed.ToString() : null;

    public static string ResolveSearxngUrl(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Var(state, WebSearxngUrlVariable) is { } fromVar && !string.IsNullOrWhiteSpace(fromVar) ? fromVar.Trim() : state.WebSearxngUrl?.Trim() ?? string.Empty;
    }

    /// <summary>A switch for the trailing edge of a <c>SettingRow</c>; the row already carries the label.</summary>
    public static Node InlineToggle(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, Command? onChange = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ToggleSwitch(key, new ToggleSwitchProps(string.Empty, IsEnabled: !managed, AutomationName: managed ? $"{label} (managed)" : label, IsOn: isOn, OnChange: onChange));
    }

    public static Node ComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string header, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, new ComboBoxProps(managed ? $"{header} (managed)" : header, options, IsEnabled: !managed, AutomationName: header, SelectedId: selectedId));
    }

    /// <summary>A select for the trailing edge of a <c>SettingRow</c>; the row already carries the label.</summary>
    public static Node InlineComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, new ComboBoxProps(string.Empty, options, IsEnabled: !managed, AutomationName: managed ? $"{label} (managed)" : label, SelectedId: selectedId));
    }

    public static string ProviderKeyFormKey(string providerId) => $"api-key-{providerId}";

    public static bool IsProviderKeyFormKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && key.StartsWith("api-key-", StringComparison.Ordinal);

    public static string SheetFormKey(string sheet)
    {
        var chars = (sheet ?? "sheet")
            .Trim()
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return "sheet-form-" + (slug.Length > 0 ? slug : "sheet");
    }
}
