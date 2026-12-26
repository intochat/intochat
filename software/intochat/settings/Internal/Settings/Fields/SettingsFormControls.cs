using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.AI.Devices;
using System.Globalization;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using static IntoChat.Sdk.UI.Kit.Kit;

namespace IntoChat.Software.Settings.Internal.Settings.Fields;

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

    public static Node RenderForm(string formKey, FormInput[] inputs, string submitLabel, string automationName, Command? onSubmit = null, bool isEnabled = true)
    {
        var fields = inputs.Select(input =>
        {
            var kind = input.Kind switch
            {
                FormFieldKind.Secret => FieldKind.Secret,
                FormFieldKind.Number => FieldKind.Number,
                FormFieldKind.Multiline => FieldKind.Multiline,
                _ => FieldKind.Text,
            };
            var field = Field(input.Label, kind, input.Placeholder, key: $"{formKey}:{input.Key}") with
            {
                Label = string.IsNullOrWhiteSpace(input.Label) ? null : input.Label,
                Value = input.Value,
            };
            return (Node)field;
        });
        var submit = Kit.Button(
            submitLabel,
            onSubmit ?? Sends(new SettingsSubmitForm(formKey)),
            ButtonVariant.Primary,
            key: $"{formKey}:submit",
            small: true) with
        {
            Enabled = isEnabled,
            AutomationName = automationName,
        };
        return VStack(Space.Sm, [.. fields, submit]);
    }

    public static Node InlineToggle(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, Command? onChange = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ToggleSwitch(key, managed ? $"{label} (managed)" : label, isOn, onChange ?? Sends(new SettingsSetToggle(key, isOn)), !managed);
    }

    public static Node ComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string header, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, managed ? $"{header} (managed)" : header, selectedId, options, Sends(new SettingsSelect(key)), !managed);
    }

    public static Node InlineComboBox(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, string? selectedId, IReadOnlyList<ComboBoxOption> options)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        return children.ComboBox(key, managed ? $"{label} (managed)" : label, selectedId, options, Sends(new SettingsSelect(key)), !managed);
    }

    public static Node FriendHandleForm() => Field("Friend's @handle", FieldKind.Text, "@handle", $"inline:{FriendHandle}")
        .InlineSave("idle", "Find friend")
        .Sends(new SettingsInlineSave("friend-handle")) with { AutomationName = "Find a friend by @handle" };

    public static Node FriendRedeemForm() => Field("Friend code", FieldKind.Text, "ABCD-1234", $"inline:{FriendRedeem}")
        .InlineSave("idle", "Redeem")
        .Sends(new SettingsInlineSave("friend-redeem")) with { AutomationName = "Redeem a friend code" };

    public const string CustomModelDrawerVariable = "ai.models.custom-drawer";

    public static Node InstallModelForm(ModelsBillingSettingsState state)
        => SettingsRules.IsManaged(state.Variables, InstallModel)
            ? new Text("Model installation is managed by your brain admin.") { Tone = "muted" }
            : Field("Model ID", FieldKind.Text, "e.g. muse-glimmer-1.5, qwen2.5-coder:14b, supertonic-3", $"inline:{InstallModel}")
                .InlineSave("idle", "Install")
                .Sends(new SettingsInlineSave("install-model")) with { AutomationName = "Install a model" };

    public static SettingsRowModel CustomModelDrawerRow(ModelsBillingSettingsState state)
    {
        var isOpen = (state.Variables ?? []).Any(static v => string.Equals(v.Key, CustomModelDrawerVariable, StringComparison.Ordinal)
            && string.Equals(v.Value, "open", StringComparison.OrdinalIgnoreCase));
        var toggleLabel = isOpen ? "Hide custom ID" : "Custom Ollama / GGUF ID";
        var nextValue = isOpen ? "closed" : "open";
        return new SettingsRowModel("models:install:custom-drawer", "Custom Ollama / GGUF ID",
            "Install any arbitrary Ollama tag or GGUF model ID.",
            Control: _ => Kit.Button(toggleLabel, new SettingsSetVariable(CustomModelDrawerVariable, nextValue), ButtonVariant.Soft, "chevron-down", "models:install:custom-toggle", small: true),
            Tag: "Advanced") { Below = isOpen ? _ => InstallModelForm(state) : null };
    }

    public static Node ModelCatalogCardActions(ModelCard card, Fit fit, InstallState installState)
    {
        var id = card.Id.Value;
        var actions = new List<Node>(3);
        if (installState is InstallState.Queued or InstallState.Downloading or InstallState.Verifying)
        {
            actions.Add(Kit.Button("Pause", new SettingsInlineSave("pause-model", id), icon: "pause", key: $"models:pause:{id}", small: true));
            actions.Add(Kit.Button("Cancel", new SettingsInlineSave("cancel-model", id), ButtonVariant.DangerSecondary, "x", $"models:cancel:{id}", small: true));
        }
        else if (installState == InstallState.Paused)
        {
            actions.Add(Kit.Button("Resume", new SettingsInlineSave("resume-model", id), ButtonVariant.Primary, Icons.Play, $"models:resume:{id}", small: true));
            actions.Add(Kit.Button("Cancel", new SettingsInlineSave("cancel-model", id), ButtonVariant.DangerSecondary, "x", $"models:cancel:{id}", small: true));
        }
        else if (installState is InstallState.Ready or InstallState.Loaded)
        {
            AppendBindRoleButtons(card, actions);
        }
        else if (fit == Fit.WontFit)
        {
            actions.Add(Kit.Button("Route to Cloud / Subscription", new SettingsNavigate("models", "providers"), ButtonVariant.Soft, "cloud", $"models:cloud:{id}", small: true));
        }
        else
        {
            var label = installState == InstallState.Failed ? "Retry download" : "Download";
            actions.Add(Kit.Button(label, new SettingsInlineSave("install-model", id), ButtonVariant.Primary, "download", $"models:download:{id}", small: true));
        }

        return new ActionRowNode(actions, MaxVisible: 3, AutomationName: $"{card.Name} model actions");
    }

    private static void AppendBindRoleButtons(ModelCard card, List<Node> actions)
    {
        var id = card.Id.Value;
        if (card.Can.HasFlag(Abilities.Text))
        {
            actions.Add(Kit.Button("Bind to Chat", new SettingsInlineSave("bind-role:chat", id), ButtonVariant.Soft, Icons.Sparkles, $"models:bind:{id}:chat", small: true));
            actions.Add(Kit.Button("Bind to Think", new SettingsInlineSave("bind-role:think", id), ButtonVariant.Soft, Icons.Sparkles, $"models:bind:{id}:think", small: true));
        }
        if (card.Can.HasFlag(Abilities.Hear)) { actions.Add(Kit.Button("Bind to Hear", new SettingsInlineSave("bind-role:hear", id), ButtonVariant.Soft, "mic", $"models:bind:{id}:hear", small: true)); }
        if (card.Can.HasFlag(Abilities.Speak)) { actions.Add(Kit.Button("Bind to Speak", new SettingsInlineSave("bind-role:speak", id), ButtonVariant.Soft, "volume-2", $"models:bind:{id}:speak", small: true)); }
        if (card.Can.HasFlag(Abilities.Embed)) { actions.Add(Kit.Button("Bind to Embed", new SettingsInlineSave("bind-role:embed", id), ButtonVariant.Soft, "database", $"models:bind:{id}:embed", small: true)); }
    }

    public static Node HardwareReadinessBanner(Hardware? hardware)
    {
        var hw = hardware ?? new Hardware(0L, 0L, []);
        var tier = HardwareReadinessTierEvaluator.EvaluateHardware(hw);
        var line = SettingsProviderProjection.FormatHardwareLine(hw);
        var message = string.IsNullOrWhiteSpace(line) ? tier.Summary : $"{line} Â· {tier.Summary}";
        var tone = tier.ReadinessTier switch { "Local Heavy" => "done", "Hybrid" => "accent", _ => "neutral" };
        return new InfoBar($"Hardware readiness Â· {tier.ReadinessTier}", message, tone, Key: "models:hardware-banner");
    }

    public static (StatusKind Kind, string Label) FitBadge(Fit fit) => fit switch
    {
        Fit.Good => (StatusKind.Done, "Ready to Run"),
        Fit.Slow => (StatusKind.NeedsYou, "Slow (CPU Spill)"),
        _ => (StatusKind.Error, "Won't Fit â€” Use Cloud"),
    };

    public static string FormatCatalogCardDetail(ModelCard card, Hardware hw, Fit fit, Install? activeInstall)
    {
        var size = card.Bytes is { } b && b > 0 ? string.Create(CultureInfo.InvariantCulture, $"{b / (1024d * 1024d * 1024d):0.##} GB") : "Runtime-managed";
        var ctx = card.ContextWindowTokens is { } c ? $" Â· {(c >= 1_000_000 ? "1M" : $"{c / 1024}K")} ctx" : string.Empty;
        var license = string.Equals(card.Id.Value, KnownModels.MuseGlimmer15.Id.Value, StringComparison.OrdinalIgnoreCase) ? " Â· Apache 2.0" : string.Empty;
        var tierNote = fit == Fit.Good && string.Equals(card.Id.Value, KnownModels.MuseGlimmer15.Id.Value, StringComparison.OrdinalIgnoreCase)
            ? $" Â· Capped {HardwareReadinessTierEvaluator.ClampContextForHardware(LlamaCppModels.MuseGlimmer15, 1_048_576, hw) / 1024}K"
            : string.Empty;
        var err = activeInstall?.State == InstallState.Failed && !string.IsNullOrWhiteSpace(activeInstall.Error) ? $" Â· {activeInstall.Error}" : string.Empty;
        return $"{card.Id.Value} Â· {card.Provider} Â· {size}{ctx}{license}{tierNote}{err}";
    }

    public static Node SearxngUrlForm(ModelsBillingSettingsState state, string? status = null, Rejected? lastRejection = null)
    {
        if (SettingsRules.IsManaged(state.Variables, SearxngUrl)) { return new Text("SearXNG endpoint is managed by your brain admin.") { Tone = "muted" }; }
        var hasError = lastRejection?.Operation == "set-searxng-url";
        var saveState = hasError ? "invalid" : (status ?? string.Empty).Contains("SearXNG", StringComparison.OrdinalIgnoreCase) ? "saved" : "idle";
        var field = (Field("SearXNG URL", FieldKind.Text, "http://localhost:8080", SearxngUrl) with { Value = ResolveSearxngUrl(state), AutomationName = "SearXNG URL" })
            .InlineSave(saveState, "Save")
            .Sends(new SettingsInlineSave("searxng-url"));
        if (hasError && lastRejection is { Messages.Length: > 0 }) { field = field with { Error = string.Join(" ", lastRejection.Messages) }; }
        return field;
    }

    public static Node McpAddFormControl(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(McpAddForm,
            [
                new FormInput("name", "Server name", Value: "", Placeholder: "docs", MaxLength: 32),
                new FormInput("url", "Server URL", Value: "", Placeholder: "https://example.org/mcp", MaxLength: 512),
                new FormInput("token", "Bearer token (optional)", FormFieldKind.Secret, Placeholder: "Bearer token…"),
                new FormInput("confirmation", "Confirmation mode (changes | none | session | every)", Value: "changes", Placeholder: "changes", MaxLength: 24),
            ], "Add MCP server", "Add MCP server", Sends(new SettingsSubmitForm(McpAddForm)), !state.IsManaged(McpAddForm));

    public static Node InferenceNodeAddFormControl(SettingsChildren children, ModelsBillingSettingsState state)
        => children.Form(InferenceNodeAddForm,
            [
                new FormInput("name", "Node slug", Value: "", Placeholder: "dgx-spark", MaxLength: 32),
                new FormInput("title", "Display name", Value: "", Placeholder: "NVIDIA DGX Spark (LAN / WireGuard)", MaxLength: 64),
                new FormInput("url", "OpenAI / NIM / vLLM endpoint", Value: "", Placeholder: "http://dgx-spark.mesh.local:8000/v1", MaxLength: 512),
                new FormInput("token", "Bearer / NGC API key (optional)", FormFieldKind.Secret, Placeholder: "nvapi-â€¦ or leave blank for local LAN"),
            ], "Connect & probe node", "Connect DGX Spark or OpenAI-compatible server", Sends(new SettingsSubmitForm(InferenceNodeAddForm)), !SettingsRules.IsManaged(state.Variables, InferenceNodeAddForm));

    public static Node ProviderKeyInlineForm(SettingsChildren children, ModelsBillingSettingsState state, ProviderCredentialDescriptor provider, bool hasVaultKey)
        => children.Form(ProviderKeyFormKey(provider.Id),
            [new FormInput(provider.SecretName, "", FormFieldKind.Secret, Placeholder: provider.Placeholder)],
            hasVaultKey ? "Replace" : "Save",
            $"{(hasVaultKey ? "Replace" : "Save")} {provider.DisplayName} API key",
            Sends(new SettingsSubmitForm(ProviderKeyFormKey(provider.Id))),
            !SettingsRules.IsManaged(state.Variables, ApiKeys));

    public static Node GitHubPatForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(GitHubPat,
            [
                new FormInput("Repository", "Repository (owner/repo)", Placeholder: "owner/repo", MaxLength: 140),
                new FormInput("PersonalAccessToken", "Personal access token", FormFieldKind.Secret, Placeholder: "github_pat_â€¦"),
                new FormInput("ConnectionSlug", "Connection slug", Value: "main", Placeholder: "main", MaxLength: 64),
            ], "Seal & connect GitHub", "Connect GitHub repository", Sends(new SettingsSubmitForm(GitHubPat)), !state.IsManaged(GitHubPat));

    public static Node PairDeviceForm(SettingsChildren children, DevicesSettingsState state)
        => children.Form(PairDevice,
            [
                new FormInput("server", "Cloud server URL", Value: state.CloudLinkUrl, Placeholder: "https://intochat.io", MaxLength: 256),
                new FormInput("code", "Pairing code", Value: "", Placeholder: "ABCD-EFGH-JKMN", MaxLength: 64),
            ], "Link this PC", "Enter pairing code", Sends(new SettingsSubmitPairing()), !SettingsRules.IsManaged(state.Variables, PairDevice));

    public static Node ConsentRow(SettingsChildren children, IReadOnlyList<UserVariableEntry>? variables, string key, string label, bool isOn, string? tag = null)
    {
        var managed = SettingsRules.IsManaged(variables, key);
        var name = managed ? $"{label} (managed)" : label;
        return new SettingRowNode($"consent:{key}", name, Control: children.ToggleSwitch(key, label, isOn, Sends(new SettingsSetDeviceConsent(key, isOn)), !managed), Tag: tag);
    }

    public static Node MunclyConnectForm(SettingsChildren children, ConnectionsSettingsState state)
        => children.Form(MunclyConnect,
            [
                new FormInput("Url", "CRM URL", Value: SettingsRules.DefaultMunclyCrmUrl, Placeholder: SettingsRules.DefaultMunclyCrmUrl, MaxLength: 512),
                new FormInput("BearerToken", "MCP Bearer Token", FormFieldKind.Secret, Placeholder: "crm_â€¦"),
            ], "Connect Muncly CRM", "Connect Muncly CRM", Sends(new SettingsSubmitForm(MunclyConnect)), !state.IsManaged(MunclyConnect));
}
