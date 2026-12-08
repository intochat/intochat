using DigitalBrain.UI;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Web;

namespace IntoChat.OS.Apps.Settings;

/// <summary>What a Settings bounded sub-screen needs to draw its controlled UI widget neurons.</summary>
internal sealed record SettingsChildren(
    Func<string, ToggleSwitchProps, Node> ToggleSwitch,
    Func<string, ComboBoxProps, Node> ComboBox,
    Func<string, FormProps, Node> Form);

/// <summary>
/// Server-side UI control neuron builders and keys for Settings and its 5 bounded-context sub-screens.
/// Every control remains a genuine DigitalBrain.UI / Kit server-side Orleans widget neuron.
/// </summary>
internal static class SettingsControls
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
    public static readonly string[] DeviceToggleKeys = [AllowClientCodeSandbox, AllowWindowsFolderGateway, AllowConsole, AllowConnectedEngineering, AllowLanMobile];

    public const string ThemeMode = "theme-mode";
    public const string BarLayout = "bar-layout";
    public const string Search = "search";
    public const string PersonalProfile = "personal-profile";
    public const string Regional = "regional";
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

    public static readonly string[] SupportedAiStackPresets =
    [
        PresetCustom,
        PresetDevDual,
        PresetOpenAiCost,
        PresetChineseCost,
    ];

    public static readonly string[] SupportedReasoningEfforts = ["default", "none", "low", "medium", "high"];

    public static readonly string[] SupportedVoicePersonas =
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

    public static Node ToggleSwitch(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, Command? onChange = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ToggleSwitch(key, new ToggleSwitchProps(managed ? $"{label} (managed)" : label, IsEnabled: !managed, AutomationName: label, IsOn: isOn, OnChange: onChange));
    }

    public static Node ComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string header, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, new ComboBoxProps(managed ? $"{header} (managed)" : header, options, IsEnabled: !managed, AutomationName: header, SelectedId: selectedId));
    }


    // Chat's "+ Add Friend" lands here: a person types a friend's @handle or the 24h code the friend shared.
    public static Node FriendHandleForm(SettingsChildren children)
        => children.Form(FriendHandle, new FormProps(
            [new FormInput("handle", "Friend's @handle", Placeholder: "@handle", MaxLength: 33)],
            "Find friend",
            AutomationName: "Find a friend by @handle",
            OnSubmit: Sends(new SettingsSubmitForm(FriendHandle))));

    public static Node FriendRedeemForm(SettingsChildren children)
        => children.Form(FriendRedeem, new FormProps(
            [new FormInput("code", "Friend code", Placeholder: "ABCD-1234", MaxLength: 64)],
            "Redeem code",
            AutomationName: "Redeem a friend code",
            OnSubmit: Sends(new SettingsSubmitForm(FriendRedeem))));

    public static Node PersonalProfileForm(SettingsChildren children, GeneralAppearanceState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, PersonalProfile);
        return children.Form(PersonalProfile, new FormProps(
            [
                new FormInput("displayName", "Display name", Value: state.DisplayName, Placeholder: "Your name", MaxLength: 64),
                new FormInput("handle", "Public @handle", Value: state.Handle, Placeholder: "handle", MaxLength: 32),
                new FormInput("avatarUrl", "Avatar picture URL (optional)", Value: state.AvatarUrl, Placeholder: "https://… or upload via Personal Profile", MaxLength: 500),
                new FormInput("bio", "Bio", FormFieldKind.Multiline, Value: state.Bio, Placeholder: "A short bio visible to friends and on /@handle", MaxLength: 280),
            ],
            "Save profile",
            IsEnabled: !managed,
            AutomationName: "Account and personal profile",
            OnSubmit: Sends(new SettingsSubmitForm(PersonalProfile))));
    }

    public static Node RegionalForm(SettingsChildren children, GeneralAppearanceState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, Regional);
        return children.Form(Regional, new FormProps(
            [
                new FormInput("displayName", "Display name", Value: state.DisplayName, MaxLength: 64),
                new FormInput("language", "Language", Value: state.Language, MaxLength: 32),
                new FormInput("timeZone", "Time zone", Value: state.TimeZone, MaxLength: 64),
                new FormInput("dateFormat", "Date format", Value: state.DateFormat, MaxLength: 32),
            ],
            "Save regional settings",
            IsEnabled: !managed,
            AutomationName: "Regional settings",
            OnSubmit: Sends(new SettingsSubmitForm(Regional))));
    }

    public static Node InstallModelForm(SettingsChildren children, ModelsBillingSettingsState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, InstallModel);
        return children.Form(InstallModel, new FormProps(
            [new FormInput("model", "Model ID", Placeholder: "e.g. qwen4-35b-a3b-uncensored, supertonic-3, gemma4:e2b", MaxLength: 120)],
            "Install model",
            IsEnabled: !managed,
            AutomationName: "Install a model",
            OnSubmit: Sends(new SettingsSubmitForm(InstallModel))));
    }

    public static Node SearxngUrlForm(SettingsChildren children, ModelsBillingSettingsState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, SearxngUrl);
        return children.Form(SearxngUrl, new FormProps(
            [new FormInput("url", "SearXNG URL", Value: ResolveSearxngUrl(state), Placeholder: "http://localhost:8080", MaxLength: 256)],
            "Save SearXNG URL",
            IsEnabled: !managed,
            AutomationName: "SearXNG URL",
            OnSubmit: Sends(new SettingsSubmitForm(SearxngUrl))));
    }

    public static Node McpAddFormControl(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(McpAddForm, new FormProps(
            [
                new FormInput("name", "Server name", Value: "", Placeholder: "docs", MaxLength: 32),
                new FormInput("url", "Server URL", Value: "", Placeholder: "https://example.org/mcp", MaxLength: 512),
                new FormInput("token", "Bearer token (optional)", FormFieldKind.Secret, Placeholder: "Bearer token…"),
            ],
            "Add MCP server",
            IsEnabled: !state.IsManaged(McpAddForm),
            AutomationName: "Add MCP server"));

    public static string ProviderKeyFormKey(string providerId) => $"api-key-{providerId}";

    public static bool IsProviderKeyFormKey(string? key)
        => !string.IsNullOrWhiteSpace(key) && key.StartsWith("api-key-", StringComparison.Ordinal);

    public static Node ProviderKeyInlineForm(
        SettingsChildren children,
        ModelsBillingSettingsState state,
        ProviderCredentialDescriptor provider,
        bool hasVaultKey)
    {
        var managed = SettingsRules.IsManaged(state.Variables, ApiKeys);
        return children.Form(ProviderKeyFormKey(provider.Id), new FormProps(
            [new FormInput(provider.SecretName, "", FormFieldKind.Secret, Placeholder: provider.Placeholder)],
            hasVaultKey ? "Replace" : "Save",
            IsEnabled: !managed,
            AutomationName: $"{(hasVaultKey ? "Replace" : "Save")} {provider.DisplayName} API key"));
    }

    public static Node GitHubPatForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(GitHubPat, new FormProps(
            [
                new FormInput("Repository", "Repository (owner/repo)", Placeholder: "owner/repo", MaxLength: 140),
                new FormInput("PersonalAccessToken", "Personal access token", FormFieldKind.Secret, Placeholder: "github_pat_…"),
                new FormInput("ConnectionSlug", "Connection slug", Value: "main", Placeholder: "main", MaxLength: 64),
            ],
            "Seal & connect GitHub",
            IsEnabled: !state.IsManaged(GitHubPat),
            AutomationName: "Connect GitHub repository"));

    // Manual pairing: the server and the code, stacked with labels and a visible submit (Enter submits too). The form carries the
    // devices screen's command, so a submit is the owner's own call to the screen (SettingsSubmitPairing), never a Submitted reaction.
    public static Node PairDeviceForm(SettingsChildren children, DevicesSettingsState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, PairDevice);
        return children.Form(PairDevice, new FormProps(
            [
                new FormInput("server", "Cloud server URL", Value: state.CloudLinkUrl, Placeholder: "https://intochat.io", MaxLength: 256),
                new FormInput("code", "Pairing code", Value: "", Placeholder: "ABCD-EFGH-JKMN", MaxLength: 64),
            ],
            "Link this PC",
            IsEnabled: !managed,
            AutomationName: "Enter pairing code",
            OnSubmit: Sends(new SettingsSubmitPairing())));
    }

    // A device consent: what this PC lends the brain, as a setting row (label, tag, the switch at the trailing edge). The switch carries
    // the screen's command (SettingsSetDeviceConsent), so a change is the owner's own call to the screen; the value drawn is the
    // screen's (IsOn), so a refused change shows the server's value again.
    public static Node ConsentRow(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, string? tag = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        var name = managed ? $"{label} (managed)" : label;
        return SettingRow($"consent:{key}", name, control: children.ToggleSwitch(key, new ToggleSwitchProps(
            "",
            IsEnabled: !managed,
            AutomationName: label,
            IsOn: isOn,
            OnChange: Sends(new SettingsSetDeviceConsent(key, isOn)))), tag: tag);
    }

    public static Node MunclyConnectForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(MunclyConnect, new FormProps(
            [
                new FormInput("Url", "CRM URL", Value: SettingsRules.DefaultMunclyCrmUrl, Placeholder: SettingsRules.DefaultMunclyCrmUrl, MaxLength: 512),
                new FormInput("BearerToken", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_…"),
            ],
            "Connect Muncly CRM",
            IsEnabled: !state.IsManaged(MunclyConnect),
            AutomationName: "Connect Muncly CRM"));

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
