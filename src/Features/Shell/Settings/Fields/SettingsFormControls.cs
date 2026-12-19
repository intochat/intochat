using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;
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

    public static Node InstallModelForm(ModelsBillingSettingsState state)
        => SettingsRules.IsManaged(state.Variables, InstallModel)
            ? MutedText("Model installation is managed by your brain admin.").ToNode()
            : InlineSaveField("Model ID", "e.g. qwen4-35b-a3b-uncensored, supertonic-3, gemma4:e2b", state: "idle", saveLabel: "Install")
                .Key($"inline:{InstallModel}").NoLabel().AutomationName("Install a model").Sends(new SettingsInlineSave("install-model")).ToNode();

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
