using DigitalBrain.Rules;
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
    public const string InferenceNodeAddForm = "inference-node-add";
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
        var explicitPreset = TryNormalizeAiStackPreset(Var(state, AiStackPresetVariable));
        if (explicitPreset is not null)
        {
            return explicitPreset;
        }

        var activeRoles = (state.Roles ?? []).Select(static row => (row.Role, row.Selected));
        return ModelPreset.InferPresetId(
            explicitPreset: null,
            activeRoles,
            isCloudTopology: state.IsCloudTopology);
    }

    public static string? TryNormalizeAiStackPreset(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && SupportedAiStackPresets.Contains(raw.Trim().ToLowerInvariant(), StringComparer.Ordinal)
            ? raw.Trim().ToLowerInvariant()
            : null;

    public static string ResolveWebSearchProvider(ModelsBillingSettingsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return TryNormalizeSearchProvider(Var(state, WebSearchProviderVariable)) ?? TryNormalizeSearchProvider(state.WebSearchProvider) ?? nameof(SearchProvider.Free);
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
        return children.ToggleSwitch(key, new ToggleSwitchProps(
            string.Empty,
            IsEnabled: !managed,
            AutomationName: managed ? $"{label} (managed)" : label,
            IsOn: isOn,
            OnChange: onChange,
            Locked: managed,
            LockedReason: managed ? "Managed by your brain admin." : null));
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

    public static readonly string[] SubmittedFormKeys =
    [
        GitHubPat,
        MunclyConnect,
        McpAddForm,
        ApiKeys,
        InferenceNodeAddForm,
    ];

    public static bool IsKnownFormChildKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var trimmed = key.Trim();
        return trimmed is GitHubPat
            or MunclyConnect
            or McpAddForm
            or InferenceNodeAddForm
            or PairDevice
            or ApiKeys
            or MemoryAddRuleForm
            or MemoryAddFactForm
            or MemoryEditItemForm
            || IsProviderKeyFormKey(trimmed)
            || trimmed.StartsWith("sheet-form-", StringComparison.Ordinal);
    }

    public static string SheetFormKey(string sheet)
    {
        var chars = (sheet ?? "sheet")
            .Trim()
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return "sheet-form-" + (slug.Length > 0 ? slug : "sheet");
    }

    public static Node FriendHandleForm()
        => InlineSaveField("Friend's @handle", "@handle", state: "idle", saveLabel: "Find friend")
            .Key($"inline:{FriendHandle}")
            .NoLabel()
            .AutomationName("Find a friend by @handle")
            .Sends(new SettingsInlineSave("friend-handle"))
            .ToNode();

    public static Node FriendRedeemForm()
        => InlineSaveField("Friend code", "ABCD-1234", state: "idle", saveLabel: "Redeem")
            .Key($"inline:{FriendRedeem}")
            .NoLabel()
            .AutomationName("Redeem a friend code")
            .Sends(new SettingsInlineSave("friend-redeem"))
            .ToNode();

    public static Node InstallModelForm(ModelsBillingSettingsState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, InstallModel);
        if (managed)
        {
            return MutedText("Model installation is managed by your brain admin.").ToNode();
        }
        return InlineSaveField("Model ID", "e.g. qwen4-35b-a3b-uncensored, supertonic-3, gemma4:e2b", state: "idle", saveLabel: "Install")
            .Key($"inline:{InstallModel}")
            .NoLabel()
            .AutomationName("Install a model")
            .Sends(new SettingsInlineSave("install-model"))
            .ToNode();
    }

    public static Node SearxngUrlForm(ModelsBillingSettingsState state, string? status = null, Rejected? lastRejection = null)
    {
        var managed = SettingsRules.IsManaged(state.Variables, SearxngUrl);
        if (managed)
        {
            return MutedText("SearXNG endpoint is managed by your brain admin.").ToNode();
        }
        var current = ResolveSearxngUrl(state);
        var hasError = lastRejection?.Operation == "set-searxng-url";
        var saveState = hasError
            ? "invalid"
            : (status ?? string.Empty).Contains("SearXNG", StringComparison.OrdinalIgnoreCase)
                ? "saved"
                : "idle";
        var field = InlineSaveField("SearXNG URL", "http://localhost:8080", state: saveState, saveLabel: "Save")
            .Key(SearxngUrl)
            .NoLabel()
            .Value(current)
            .AutomationName("SearXNG URL")
            .Sends(new SettingsInlineSave("searxng-url"));
        if (hasError && lastRejection is { Messages.Length: > 0 })
        {
            field = field.Error(string.Join(" ", lastRejection.Messages));
        }
        return field.ToNode();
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

    public static Node InferenceNodeAddFormControl(SettingsChildren children, ModelsBillingSettingsState state)
    {
        var managed = SettingsRules.IsManaged(state.Variables, InferenceNodeAddForm);
        return children.Form(InferenceNodeAddForm, new FormProps(
            [
                new FormInput("name", "Node slug", Value: "", Placeholder: "dgx-spark", MaxLength: 32),
                new FormInput("title", "Display name", Value: "", Placeholder: "NVIDIA DGX Spark (LAN / WireGuard)", MaxLength: 64),
                new FormInput("url", "OpenAI / NIM / vLLM endpoint", Value: "", Placeholder: "http://dgx-spark.mesh.local:8000/v1", MaxLength: 512),
                new FormInput("token", "Bearer / NGC API key (optional)", FormFieldKind.Secret, Placeholder: "nvapi-… or leave blank for local LAN"),
            ],
            "Connect & probe node",
            IsEnabled: !managed,
            AutomationName: "Connect DGX Spark or OpenAI-compatible server"));
    }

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

    public static Node ConsentRow(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, string? tag = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        var name = managed ? $"{label} (managed)" : label;
        return SettingRow($"consent:{key}", name, control: children.ToggleSwitch(key, new ToggleSwitchProps(
            "",
            IsEnabled: !managed,
            AutomationName: label,
            IsOn: isOn,
            OnChange: Sends(new SettingsSetDeviceConsent(key, isOn)),
            Locked: managed,
            LockedReason: managed ? "Managed by your brain admin." : null)), tag: tag);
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
}
