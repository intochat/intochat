using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI.Rules;
using System.Text.Json.Serialization;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.AI.Connections;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Cloud.Devices;
using IntoChat.Sdk.Cloud.Devices.Enrollment;
using IntoChat.Sdk.Cloud.Devices.Routing;
using IntoChat.Sdk.UI.Host.Protocol.Compute;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Ai;

internal sealed record SettingsModelChoice(string Id, string Label, bool Available = true, string? Reason = null);
internal sealed record SettingsRoleRow(ModelRole Role, string? Selected, SettingsModelChoice[] Choices);
internal sealed record SettingsProviderRow(AiProvider Provider, string Label, string Icon, string Status);

internal sealed record ModelsBillingSettingsState(
    string DefaultModel = "",
    SettingsRoleRow[]? Roles = null,
    SettingsProviderRow[]? Providers = null,
    string LocalOllamaEndpoint = IntoChatOSNames.LocalOllamaEndpoint,
    DeviceView? Device = null,
    bool AllowClientCodeSandbox = false,
    string? ReasoningEffort = null,
    string? VoicePersona = null,
    string? WebSearchProvider = null,
    string? WebSearxngUrl = null,
    string ComputeSpendUsd = "$0.00",
    long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    bool ComputeBudgetExceeded = false,
    string ComputeRowsSummary = "0 model(s) metered",
    IReadOnlyDictionary<string, bool>? SecretStatuses = null,
    IReadOnlyList<UserVariableEntry>? Variables = null,
    bool IsCloudTopology = false,
    InferenceNodeView[]? InferenceNodes = null)
{
    public ModelsBillingSettingsState()
        : this(AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [JsonIgnore]
    public string ComputeBudgetUsd => MonthlyBudgetMicros > 0 ? SettingsRules.FormatUsd(MonthlyBudgetMicros) : "Uncapped";

    [JsonIgnore]
    public Rule ValidBudgetCapInvariant => SettingsRules.ValidateBudget(MonthlyBudgetMicros);

    public Decision<ModelsBillingSettingsState> ApplyBudgetCap(long monthlyBudgetMicros)
        => Decision.Check("set-budget", SettingsRules.ValidateBudget(monthlyBudgetMicros)) is { } rejected
            ? rejected
            : Decision.Accept(this with { MonthlyBudgetMicros = monthlyBudgetMicros });

    public ModelsBillingSettingsState WithUserVariables(UserSettingsState? user)
    {
        if (user is null) { return this; }
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return this with
        {
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? DefaultModel : user.DefaultModel.Trim(),
            Variables = vars,
            AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, AllowClientCodeSandbox),
            ReasoningEffort = SettingsControls.TryNormalizeReasoningEffort(vars.FirstOrDefault(v => v.Key == SettingsControls.ReasoningEffortVariable)?.Value) ?? ReasoningEffort,
            VoicePersona = SettingsControls.TryNormalizeVoicePersona(vars.FirstOrDefault(v => v.Key == SettingsControls.VoicePersonaVariable)?.Value) ?? VoicePersona,
        };
    }

    public ModelsBillingSettingsState WithCatalog(
        (SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device) info,
        bool useAutoModel = false,
        DeviceView? deviceOverride = null) => this with
        {
            DefaultModel = useAutoModel && !string.IsNullOrWhiteSpace(info.AutomaticModel) ? info.AutomaticModel : DefaultModel,
            Roles = info.Roles.Length > 0 ? info.Roles : Roles,
            Providers = info.Providers.Length > 0 ? info.Providers : Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = deviceOverride ?? info.Device ?? Device,
        };

    public ModelsBillingSettingsState WithCompute(ComputeState? compute) => compute is null ? this : this with
    {
        ComputeSpendUsd = SettingsRules.FormatUsd(compute.SpentMicros),
        MonthlyBudgetMicros = compute.MonthlyBudgetMicros,
        ComputeBudgetExceeded = compute.BudgetExceeded,
        ComputeRowsSummary = $"{compute.Rows.Length} model(s) metered",
    };
}