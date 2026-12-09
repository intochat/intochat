using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Fields;

/// <summary>The form builders Settings mounts as control children. They share their keys with <see cref="SettingsControls"/>.</summary>
internal static partial class SettingsControls
{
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
}
