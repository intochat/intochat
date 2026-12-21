using System.Globalization;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Runtimes.LlamaCpp;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Fields;

internal static partial class SettingsControls
{
    public static readonly string[] SubmittedFormKeys = [GitHubPat, MunclyConnect, McpAddForm, ApiKeys, InferenceNodeAddForm];

    public static string ProviderKeyFormKey(string providerId) => $"api-key-{providerId}";
    public static bool IsProviderKeyFormKey(string? key) => !string.IsNullOrWhiteSpace(key) && key.StartsWith("api-key-", StringComparison.Ordinal);

    public static bool IsKnownFormChildKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) { return false; }
        var t = key.Trim();
        return t is GitHubPat or MunclyConnect or McpAddForm or InferenceNodeAddForm or PairDevice or ApiKeys or MemoryAddRuleForm or MemoryAddFactForm or MemoryEditItemForm
            || IsProviderKeyFormKey(t)
            || t.StartsWith("sheet-form-", StringComparison.Ordinal);
    }

    public static string SheetFormKey(string sheet)
    {
        var chars = (sheet ?? "sheet").Trim().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? char.ToLowerInvariant(ch) : '-').ToArray();
        var slug = new string(chars).Trim('-');
        return "sheet-form-" + (slug.Length > 0 ? slug : "sheet");
    }

    public static Node InlineToggle(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, Command? onChange = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ToggleSwitch(key, new ToggleSwitchProps(
            string.Empty, IsEnabled: !managed, AutomationName: managed ? $"{label} (managed)" : label,
            IsOn: isOn, OnChange: onChange, Locked: managed, LockedReason: managed ? "Managed by your brain admin." : null));
    }

    public static Node ComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string header, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, new ComboBoxProps(managed ? $"{header} (managed)" : header, options, IsEnabled: !managed, AutomationName: header, SelectedId: selectedId));
    }

    public static Node InlineComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, new ComboBoxProps(string.Empty, options, IsEnabled: !managed, AutomationName: managed ? $"{label} (managed)" : label, SelectedId: selectedId));
    }

    public static Node FriendHandleForm() => InlineSaveField("Friend's @handle", "@handle", state: "idle", saveLabel: "Find friend")
        .Key($"inline:{FriendHandle}").NoLabel().AutomationName("Find a friend by @handle").Sends(new SettingsInlineSave("friend-handle")).ToNode();

    public static Node FriendRedeemForm() => InlineSaveField("Friend code", "ABCD-1234", state: "idle", saveLabel: "Redeem")
        .Key($"inline:{FriendRedeem}").NoLabel().AutomationName("Redeem a friend code").Sends(new SettingsInlineSave("friend-redeem")).ToNode();

    public const string CustomModelDrawerVariable = "ai.models.custom-drawer";

    public static Node InstallModelForm(ModelsBillingSettingsState state)
        => SettingsRules.IsManaged(state.Variables, InstallModel)
            ? MutedText("Model installation is managed by your brain admin.").ToNode()
            : InlineSaveField("Model ID", "e.g. muse-glimmer-1.5, qwen2.5-coder:14b, supertonic-3", state: "idle", saveLabel: "Install")
                .Key($"inline:{InstallModel}").NoLabel().AutomationName("Install a model").Sends(new SettingsInlineSave("install-model")).ToNode();

    public static SettingsRowModel CustomModelDrawerRow(ModelsBillingSettingsState state)
    {
        var isOpen = (state.Variables ?? []).Any(static v => string.Equals(v.Key, CustomModelDrawerVariable, StringComparison.Ordinal)
            && string.Equals(v.Value, "open", StringComparison.OrdinalIgnoreCase));
        var toggleLabel = isOpen ? "Hide custom ID" : "Custom Ollama / GGUF ID";
        var nextValue = isOpen ? "closed" : "open";
        return new SettingsRowModel("models:install:custom-drawer", "Custom Ollama / GGUF ID",
            "Install any arbitrary Ollama tag or GGUF model ID.",
            Control: _ => SoftButton(toggleLabel, "chevron-down").Key("models:install:custom-toggle").Small().Sends(new SettingsSetVariable(CustomModelDrawerVariable, nextValue)).ToNode(),
            Below: isOpen ? _ => InstallModelForm(state) : null,
            Tag: "Advanced");
    }

    public static Node ModelCatalogCardActions(ModelCard card, Fit fit, InstallState installState)
    {
        var id = card.Id.Value;
        var actions = new List<Node>(3);
        if (installState is InstallState.Queued or InstallState.Downloading or InstallState.Verifying)
        {
            actions.Add(Button("Pause", "pause").Key($"models:pause:{id}").Small().Sends(new SettingsInlineSave("pause-model", id)).ToNode());
            actions.Add(DangerButton("Cancel", "x").Key($"models:cancel:{id}").Small().Sends(new SettingsInlineSave("cancel-model", id)).ToNode());
        }
        else if (installState == InstallState.Paused)
        {
            actions.Add(PrimaryButton("Resume", Icons.Play).Key($"models:resume:{id}").Small().Sends(new SettingsInlineSave("resume-model", id)).ToNode());
            actions.Add(DangerButton("Cancel", "x").Key($"models:cancel:{id}").Small().Sends(new SettingsInlineSave("cancel-model", id)).ToNode());
        }
        else if (installState is InstallState.Ready or InstallState.Loaded)
        {
            AppendBindRoleButtons(card, actions);
        }
        else if (fit == Fit.WontFit)
        {
            actions.Add(SoftButton("Route to Cloud / Subscription", "cloud").Key($"models:cloud:{id}").Small().Sends(new SettingsNavigate("models", "providers")).ToNode());
        }
        else
        {
            var label = installState == InstallState.Failed ? "Retry download" : "Download";
            actions.Add(PrimaryButton(label, "download").Key($"models:download:{id}").Small().Sends(new SettingsInlineSave("install-model", id)).ToNode());
        }

        return OverflowSafeActionRow(actions, maxVisible: 3, automationName: $"{card.Name} model actions");
    }

    private static void AppendBindRoleButtons(ModelCard card, List<Node> actions)
    {
        var id = card.Id.Value;
        if (card.Can.HasFlag(Abilities.Text))
        {
            actions.Add(SoftButton("Bind to Chat", Icons.Sparkles).Key($"models:bind:{id}:chat").Small().Sends(new SettingsInlineSave("bind-role:chat", id)).ToNode());
            actions.Add(SoftButton("Bind to Think", Icons.Sparkles).Key($"models:bind:{id}:think").Small().Sends(new SettingsInlineSave("bind-role:think", id)).ToNode());
        }
        if (card.Can.HasFlag(Abilities.Hear)) { actions.Add(SoftButton("Bind to Hear", "mic").Key($"models:bind:{id}:hear").Small().Sends(new SettingsInlineSave("bind-role:hear", id)).ToNode()); }
        if (card.Can.HasFlag(Abilities.Speak)) { actions.Add(SoftButton("Bind to Speak", "volume-2").Key($"models:bind:{id}:speak").Small().Sends(new SettingsInlineSave("bind-role:speak", id)).ToNode()); }
        if (card.Can.HasFlag(Abilities.Embed)) { actions.Add(SoftButton("Bind to Embed", "database").Key($"models:bind:{id}:embed").Small().Sends(new SettingsInlineSave("bind-role:embed", id)).ToNode()); }
    }

    public static Node HardwareReadinessBanner(Hardware? hardware)
    {
        var hw = hardware ?? new Hardware(0L, 0L, []);
        var tier = HardwareReadinessTierEvaluator.EvaluateHardware(hw);
        var line = SettingsProviderProjection.FormatHardwareLine(hw);
        var message = string.IsNullOrWhiteSpace(line) ? tier.Summary : $"{line} · {tier.Summary}";
        var tone = tier.ReadinessTier switch { "Local Heavy" => "done", "Hybrid" => "accent", _ => "neutral" };
        return Banner($"Hardware readiness · {tier.ReadinessTier}", message, tone: tone, key: "models:hardware-banner");
    }

    public static (StatusKind Kind, string Label) FitBadge(Fit fit) => fit switch
    {
        Fit.Good => (StatusKind.Done, "Ready to Run"),
        Fit.Slow => (StatusKind.NeedsYou, "Slow (CPU Spill)"),
        _ => (StatusKind.Error, "Won't Fit — Use Cloud"),
    };

    public static string FormatCatalogCardDetail(ModelCard card, Hardware hw, Fit fit, Install? activeInstall)
    {
        var size = card.Bytes is { } b && b > 0 ? string.Create(CultureInfo.InvariantCulture, $"{b / (1024d * 1024d * 1024d):0.##} GB") : "Runtime-managed";
        var ctx = card.ContextWindowTokens is { } c ? $" · {(c >= 1_000_000 ? "1M" : $"{c / 1024}K")} ctx" : string.Empty;
        var license = string.Equals(card.Id.Value, KnownModels.MuseGlimmer15.Id.Value, StringComparison.OrdinalIgnoreCase) ? " · Apache 2.0" : string.Empty;
        var tierNote = fit == Fit.Good && string.Equals(card.Id.Value, KnownModels.MuseGlimmer15.Id.Value, StringComparison.OrdinalIgnoreCase)
            ? $" · Capped {HardwareReadinessTierEvaluator.ClampContextForHardware(LlamaCppModels.MuseGlimmer15, 1_048_576, hw) / 1024}K"
            : string.Empty;
        var err = activeInstall?.State == InstallState.Failed && !string.IsNullOrWhiteSpace(activeInstall.Error) ? $" · {activeInstall.Error}" : string.Empty;
        return $"{card.Id.Value} · {card.Provider} · {size}{ctx}{license}{tierNote}{err}";
    }

    public static Node SearxngUrlForm(ModelsBillingSettingsState state, string? status = null, Rejected? lastRejection = null)
    {
        if (SettingsRules.IsManaged(state.Variables, SearxngUrl)) { return MutedText("SearXNG endpoint is managed by your brain admin.").ToNode(); }
        var hasError = lastRejection?.Operation == "set-searxng-url";
        var saveState = hasError ? "invalid" : (status ?? string.Empty).Contains("SearXNG", StringComparison.OrdinalIgnoreCase) ? "saved" : "idle";
        var field = InlineSaveField("SearXNG URL", "http://localhost:8080", state: saveState, saveLabel: "Save")
            .Key(SearxngUrl).NoLabel().Value(ResolveSearxngUrl(state)).AutomationName("SearXNG URL").Sends(new SettingsInlineSave("searxng-url"));
        if (hasError && lastRejection is { Messages.Length: > 0 }) { field = field.Error(string.Join(" ", lastRejection.Messages)); }
        return field.ToNode();
    }

    public static Node McpAddFormControl(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(McpAddForm, new FormProps(
            [
                new FormInput("name", "Server name", Value: "", Placeholder: "docs", MaxLength: 32),
                new FormInput("url", "Server URL", Value: "", Placeholder: "https://example.org/mcp", MaxLength: 512),
                new FormInput("token", "Bearer token (optional)", FormFieldKind.Secret, Placeholder: "Bearer token…"),
            ], "Add MCP server", IsEnabled: !state.IsManaged(McpAddForm), AutomationName: "Add MCP server"));

    public static Node InferenceNodeAddFormControl(SettingsChildren children, ModelsBillingSettingsState state)
        => children.Form(InferenceNodeAddForm, new FormProps(
            [
                new FormInput("name", "Node slug", Value: "", Placeholder: "dgx-spark", MaxLength: 32),
                new FormInput("title", "Display name", Value: "", Placeholder: "NVIDIA DGX Spark (LAN / WireGuard)", MaxLength: 64),
                new FormInput("url", "OpenAI / NIM / vLLM endpoint", Value: "", Placeholder: "http://dgx-spark.mesh.local:8000/v1", MaxLength: 512),
                new FormInput("token", "Bearer / NGC API key (optional)", FormFieldKind.Secret, Placeholder: "nvapi-… or leave blank for local LAN"),
            ], "Connect & probe node", IsEnabled: !SettingsRules.IsManaged(state.Variables, InferenceNodeAddForm), AutomationName: "Connect DGX Spark or OpenAI-compatible server"));

    public static Node ProviderKeyInlineForm(SettingsChildren children, ModelsBillingSettingsState state, ProviderCredentialDescriptor provider, bool hasVaultKey)
        => children.Form(ProviderKeyFormKey(provider.Id), new FormProps(
            [new FormInput(provider.SecretName, "", FormFieldKind.Secret, Placeholder: provider.Placeholder)],
            hasVaultKey ? "Replace" : "Save", IsEnabled: !SettingsRules.IsManaged(state.Variables, ApiKeys),
            AutomationName: $"{(hasVaultKey ? "Replace" : "Save")} {provider.DisplayName} API key"));

    public static Node GitHubPatForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(GitHubPat, new FormProps(
            [
                new FormInput("Repository", "Repository (owner/repo)", Placeholder: "owner/repo", MaxLength: 140),
                new FormInput("PersonalAccessToken", "Personal access token", FormFieldKind.Secret, Placeholder: "github_pat_…"),
                new FormInput("ConnectionSlug", "Connection slug", Value: "main", Placeholder: "main", MaxLength: 64),
            ], "Seal & connect GitHub", IsEnabled: !state.IsManaged(GitHubPat), AutomationName: "Connect GitHub repository"));

    public static Node PairDeviceForm(SettingsChildren children, DevicesSettingsState state)
        => children.Form(PairDevice, new FormProps(
            [
                new FormInput("server", "Cloud server URL", Value: state.CloudLinkUrl, Placeholder: "https://intochat.io", MaxLength: 256),
                new FormInput("code", "Pairing code", Value: "", Placeholder: "ABCD-EFGH-JKMN", MaxLength: 64),
            ], "Link this PC", IsEnabled: !SettingsRules.IsManaged(state.Variables, PairDevice), AutomationName: "Enter pairing code", OnSubmit: Sends(new SettingsSubmitPairing())));

    public static Node ConsentRow(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, string? tag = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        var name = managed ? $"{label} (managed)" : label;
        return SettingRow($"consent:{key}", name, control: children.ToggleSwitch(key, new ToggleSwitchProps(
            "", IsEnabled: !managed, AutomationName: label, IsOn: isOn,
            OnChange: Sends(new SettingsSetDeviceConsent(key, isOn)), Locked: managed, LockedReason: managed ? "Managed by your brain admin." : null)), tag: tag);
    }

    public static Node MunclyConnectForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(MunclyConnect, new FormProps(
            [
                new FormInput("Url", "CRM URL", Value: SettingsRules.DefaultMunclyCrmUrl, Placeholder: SettingsRules.DefaultMunclyCrmUrl, MaxLength: 512),
                new FormInput("BearerToken", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_…"),
            ], "Connect Muncly CRM", IsEnabled: !state.IsManaged(MunclyConnect), AutomationName: "Connect Muncly CRM"));
}
