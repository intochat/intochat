using System.Globalization;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Model;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Settings.Sections;


public sealed record SettingsModelChoice(
    string Id,
    string Label,
    bool Available = true,
    string? Reason = null);

public sealed record SettingsRoleRow(
    ModelRole Role,
    string? Selected,
    SettingsModelChoice[] Choices);

public sealed record SettingsProviderRow(
    AiProvider Provider,
    string Label,
    string Icon,
    string Status);

/// <summary>One external credential-vault provider and what this brain can see from it. A provider with no registered
/// client is still listed as not linked, so the page never hides half the story.</summary>
public sealed record CredentialVaultStatus(
    CredentialVaultProvider Provider,
    string Title,
    string ConfigSection,
    string Scheme,
    string Detail,
    bool Connected,
    IReadOnlyList<VaultItemSummary> Items);

public sealed record ModelsBillingSettingsState(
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
    IReadOnlyList<CredentialVaultStatus>? ExternalVaults = null,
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

    [Invariant("Monthly compute budget cap is non-negative and within platform bounds."), JsonIgnore]
    public Rule ValidBudgetCapInvariant => SettingsRules.ValidateBudget(MonthlyBudgetMicros);

    public Decision<ModelsBillingSettingsState> ApplyBudgetCap([Sample(50_000_000L, 0L, 500_000L)] long monthlyBudgetMicros)
    {
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(monthlyBudgetMicros)) is { } rejected) { return rejected; }
        return Decision.Accept(this with
        {
            MonthlyBudgetMicros = monthlyBudgetMicros,
        });
    }

    [IgnoreExplore]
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

    [IgnoreExplore]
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

    [IgnoreExplore]
    public ModelsBillingSettingsState WithCompute(ComputeState? compute)
    {
        if (compute is null) { return this; }
        return this with
        {
            ComputeSpendUsd = SettingsRules.FormatUsd(compute.SpentMicros),
            MonthlyBudgetMicros = compute.MonthlyBudgetMicros,
            ComputeBudgetExceeded = compute.BudgetExceeded,
            ComputeRowsSummary = $"{compute.Rows.Length} model(s) metered",
        };
    }
}
