using IntoChat.Software.Settings.Internal.Settings.Rendering;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Models;
using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;

namespace IntoChat.Software.Settings.Internal.Settings.Fields
{
    internal abstract record SettingsField(string Id, string Label, string? Help = null);

    internal sealed record ChoiceField(
        string Id,
        string Label,
        string? Help,
        string Key,
        string? SelectedId,
        IReadOnlyList<ComboBoxOption> Options,
        bool Managed = false) : SettingsField(Id, Label, Help);

    internal sealed record ActionField(
        string Id,
        string Label,
        string? Help,
        Func<SettingsContext, Node> Control) : SettingsField(Id, Label, Help);

    internal static class SettingsFields
    {
        public static SettingsGroupModel Group(
            string id, string title, SettingsContext context, IReadOnlyList<SettingsField> fields,
            string? description = null, Func<SettingsContext, Node?>? trailing = null)
            => new(id, title, [.. fields.Select(field => Row(field, context))], description, trailing);

        public static SettingsRowModel Row(SettingsField field, SettingsContext context)
        {
            ArgumentNullException.ThrowIfNull(field);
            return new SettingsRowModel(field.Id, field.Label, field.Help, Control: _ => Control(field, context));
        }

        private static Node? Control(SettingsField field, SettingsContext context) => field switch
        {
            ChoiceField choice => context.Children.ComboBox(
                choice.Key,
                choice.Managed ? $"{choice.Label} (managed)" : choice.Label,
                choice.SelectedId,
                choice.Options,
                IntoChat.Sdk.UI.Kit.Kit.Sends(new SettingsSelect(choice.Key)),
                !choice.Managed),
            ActionField action => action.Control(context),
            _ => null,
        };
    }
}

namespace IntoChat.Software.Settings.Internal.Settings.Fields
{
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
        public const string InferenceNodeAddForm = "inference-node-add";
        public const string ApiKeys = "api-keys";
        public const string GitHubPat = "github-pat";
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

        private static readonly string[] SupportedAiStackPresets = [PresetCustom, PresetDevDual, PresetOpenAiCost, PresetChineseCost];
        private static readonly string[] SupportedReasoningEfforts = ["default", "none", "low", "medium", "high"];
        private static readonly string[] SupportedVoicePersonas =
        [
            "default", "Heart", "Bella", "Emma", "Nova", "Fenrir", "George", "Daniel", "Michael",
            "F1", "F2", "M1", "M2", "marin", "cedar", "coral", "sage", "alloy", "verse", "Kore", "Puck", "Aoede", "Charon",
        ];

        public static string RoleKey(ModelRole role) => $"role-{role.ToString().ToLowerInvariant()}";
        public static ModelRole? RoleOf(string? key) => string.IsNullOrEmpty(key) ? null : Enum.GetValues<ModelRole>().Cast<ModelRole?>().FirstOrDefault(r => string.Equals(RoleKey(r!.Value), key, StringComparison.Ordinal));
        private static string? Var(ModelsBillingSettingsState state, string key) => (state.Variables ?? []).FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.Ordinal))?.Value;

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
            if (TryNormalizeAiStackPreset(Var(state, AiStackPresetVariable)) is { } explicitPreset) { return explicitPreset; }
            return ModelPreset.InferPresetId(null, (state.Roles ?? []).Select(static row => (row.Role, row.Selected)), state.IsCloudTopology);
        }

        public static string? TryNormalizeAiStackPreset(string? raw)
            => !string.IsNullOrWhiteSpace(raw) && SupportedAiStackPresets.Contains(raw.Trim().ToLowerInvariant(), StringComparer.Ordinal) ? raw.Trim().ToLowerInvariant() : null;

        private static readonly string[] SupportedSearchProviders = ["Off", "Free", "Searxng", "Brave", "Tavily", "Native"];

        public static string ResolveWebSearchProvider(ModelsBillingSettingsState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            return TryNormalizeSearchProvider(Var(state, WebSearchProviderVariable)) ?? TryNormalizeSearchProvider(state.WebSearchProvider) ?? "Free";
        }

        public static string? TryNormalizeSearchProvider(string? raw)
            => !string.IsNullOrWhiteSpace(raw)
                ? SupportedSearchProviders.FirstOrDefault(p => string.Equals(p, raw.Trim(), StringComparison.OrdinalIgnoreCase))
                : null;

        public static string ResolveSearxngUrl(ModelsBillingSettingsState state)
        {
            ArgumentNullException.ThrowIfNull(state);
            return Var(state, WebSearxngUrlVariable) is { } fromVar && !string.IsNullOrWhiteSpace(fromVar) ? fromVar.Trim() : state.WebSearxngUrl?.Trim() ?? string.Empty;
        }
    }
}
