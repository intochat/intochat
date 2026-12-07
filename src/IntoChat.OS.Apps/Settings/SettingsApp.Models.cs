/*
# SettingsApp.Models
Bounded AI Models, Providers, Role Assignments, Local Installs, Web Search, API Keys Vault, and Compute Billing slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Apps.Settings;

public sealed record ModelsBillingSettingsState(
    string Section = "models",
    string? SubPage = null,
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
    string ComputeBudgetUsd = "$50.00",
    long MonthlyBudgetMicros = ComputeState.DefaultMonthlyBudgetMicros,
    bool ComputeBudgetExceeded = false,
    string ComputeRowsSummary = "0 model(s) metered",
    IReadOnlyDictionary<string, bool>? SecretStatuses = null,
    IReadOnlyList<UserVariableEntry>? Variables = null,
    bool ExternalVaultConnected = false,
    IReadOnlyList<VaultItemSummary>? ExternalVaultItems = null)
{
    public ModelsBillingSettingsState()
        : this(AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [Invariant("Monthly compute budget cap is positive and within platform bounds."), JsonIgnore]
    public Rule ValidBudgetCapInvariant => SettingsRules.ValidateBudget(MonthlyBudgetMicros);

    public Decision<ModelsBillingSettingsState> ApplyBudgetCap([Sample(50_000_000L, 0L)] long monthlyBudgetMicros)
    {
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(monthlyBudgetMicros)) is { } rejected) { return rejected; }
        return Decision.Accept(this with
        {
            Section = "billing",
            MonthlyBudgetMicros = monthlyBudgetMicros,
            ComputeBudgetUsd = SettingsRules.FormatUsd(monthlyBudgetMicros),
        });
    }
}

public sealed partial class SettingsApp
{
    private static readonly (string Key, string Provider)[] ProviderKeys =
    [
        ("ANTHROPIC_API_KEY", "anthropic"), ("OPENAI_API_KEY", "openai"), ("GOOGLE_API_KEY", "google"),
        ("OPENROUTER_API_KEY", "openrouter"), ("XAI_API_KEY", "xai"), ("BRAVE_API_KEY", "brave"), ("TAVILY_API_KEY", "tavily"),
    ];

    private IModelCatalog? ModelCatalog => OptionalNeuron<IModelCatalog>("main");
    private ICompute? Compute => OptionalNeuron<ICompute>("compute");

    private Node RenderModelsSlice(ModelsBillingSettingsState state) => state.Section switch
    {
        "billing" => SettingsWorkspaceAndSystemView.RenderBillingSection(state),
        "keys" => SettingsConnectionsAndKeysView.RenderKeysSection(state, ChildBuilders),
        _ => SettingsModelsAndWebView.RenderModelsSection(state, state.SubPage, ChildBuilders),
    };

    private async Task<ModelsBillingSettingsState> HydrateModelsSliceAsync(
        ModelsBillingSettingsState current, string section, string? subPage, UserSettingsState? user, bool resolveAutomaticModel = false)
    {
        var next = current with { Section = section, SubPage = subPage };
        resolveAutomaticModel &= string.IsNullOrWhiteSpace(user?.DefaultModel);
        if (user is not null)
        {
            var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
            next = next with
            {
                DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? next.DefaultModel : user.DefaultModel.Trim(),
                Variables = vars,
                AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, next.AllowClientCodeSandbox),
                ReasoningEffort = SettingsControls.TryNormalizeReasoningEffort(vars.FirstOrDefault(v => v.Key == SettingsControls.ReasoningEffortVariable)?.Value) ?? next.ReasoningEffort,
                VoicePersona = SettingsControls.TryNormalizeVoicePersona(vars.FirstOrDefault(v => v.Key == SettingsControls.VoicePersonaVariable)?.Value) ?? next.VoicePersona,
            };
        }

        if (section == "billing") { return await ReadComputeSummaryAsync(next); }
        if (section == "keys")
        {
            var (vaultConnected, vaultItems) = await InspectExternalCredentialVaultsAsync();
            return next with
            {
                SecretStatuses = await InspectSecretStatusesAsync(),
                ExternalVaultConnected = vaultConnected,
                ExternalVaultItems = vaultItems,
            };
        }

        var info = await TryReadModelCatalogAsync(next, next.DefaultModel);
        next = next with
        {
            DefaultModel = resolveAutomaticModel && !string.IsNullOrWhiteSpace(info.AutomaticModel) ? info.AutomaticModel : next.DefaultModel,
            Roles = info.Roles,
            Providers = info.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device,
        };
        if (string.Equals(subPage, "web-tools", StringComparison.OrdinalIgnoreCase))
        {
            var (webProvider, searxngUrl) = ResolveWebSearchSettings(next, next.Variables ?? []);
            next = next with { SecretStatuses = await InspectSecretStatusesAsync(), WebSearchProvider = webProvider, WebSearxngUrl = searxngUrl };
        }

        return next;
    }

    [On]
    public async Task SetBudget(SettingsSetBudget request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.Models.ApplyBudgetCap(request.MonthlyBudgetMicros);
        if (decision.IsRefused) { await RejectAsync(decision.Rejection!); return; }

        var nextModels = decision.Next!;
        if (Compute is { } compute)
        {
            await compute.SetBudget(request.MonthlyBudgetMicros);
            nextModels = await ReadComputeSummaryAsync(nextModels);
        }

        await ApplyOutcomeAsync(
            State with { Models = nextModels },
            new SettingsActionResult($"Updated monthly compute cap to {nextModels.ComputeBudgetUsd}.", NavigateSection: "billing"));
    }

    [On]
    public async Task OnInstallChanged(InstallChanged? changed)
    {
        if (changed is null) { return; }
        var info = await TryReadModelCatalogAsync(State.Models, State.Models.DefaultModel);
        await Show(State with
        {
            Models = State.Models with
            {
                Roles = info.Roles.Length > 0 ? info.Roles : State.Models.Roles,
                Providers = info.Providers.Length > 0 ? info.Providers : State.Models.Providers,
                LocalOllamaEndpoint = info.LocalEndpoint,
                Device = info.Device ?? State.Models.Device,
            },
        });
    }

    private Task HandleModelsSelectionChangedAsync(string? key, string selectedId)
    {
        if (SettingsControls.RoleOf(key) is { } role) { return SetRoleAsync(role, selectedId); }
        return key switch
        {
            SettingsControls.WebSearchProvider => SetModelsVariableChoiceAsync(SettingsControls.WebSearchProviderVariable, SettingsControls.TryNormalizeSearchProvider(selectedId), (s, v) => s with { WebSearchProvider = v }),
            SettingsControls.ReasoningEffort => SetModelsVariableChoiceAsync(SettingsControls.ReasoningEffortVariable, SettingsControls.TryNormalizeReasoningEffort(selectedId), (s, v) => s with { ReasoningEffort = v }),
            SettingsControls.VoicePersona => SetModelsVariableChoiceAsync(SettingsControls.VoicePersonaVariable, SettingsControls.TryNormalizeVoicePersona(selectedId), (s, v) => s with { VoicePersona = v }),
            _ => Task.CompletedTask,
        };
    }

    private async Task SetRoleAsync(ModelRole role, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) { return; }
        var trimmed = modelId.Trim();
        var chosen = new ModelId(trimmed);
        var persisted = false;
        Exception? lastError = null;
        if (TryBrainOrNull() is { Value.Length: > 0 } && ModelCatalog is { } catalog)
        {
            try { await catalog.SetRole(role, chosen); persisted = true; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                Log.LogWarning(ex, "IModelCatalog.SetRole failed for {Role}={Model}; falling back to IUserSettings.", role, trimmed);
            }
        }
        if (!persisted)
        {
            try { await UserSettings.SetRole(role, chosen); persisted = true; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                Log.LogWarning(ex, "IUserSettings.SetRole failed for {Role}={Model}.", role, trimmed);
            }
        }
        if (!persisted)
        {
            await RejectAsync(new Rejected("set-role", ["persistence-failed"], [lastError?.Message is { Length: > 0 } msg ? msg : "Could not save model role selection."]));
            return;
        }

        var nextDefault = role == ModelRole.Chat ? trimmed : State.Models.DefaultModel;
        var info = await TryReadModelCatalogAsync(State.Models, nextDefault);
        var baseRoles = info.Roles.Length > 0 ? info.Roles : (State.Models.Roles is { Length: > 0 } r ? r : SettingsProviderProjection.DefaultRoles(State.Models));
        await Show(State with
        {
            Models = State.Models with
            {
                DefaultModel = nextDefault,
                Roles = baseRoles.Select(row => row.Role == role ? row with { Selected = trimmed } : row).ToArray(),
                Providers = info.Providers.Length > 0 ? info.Providers : State.Models.Providers,
                LocalOllamaEndpoint = info.LocalEndpoint,
                Device = info.Device ?? State.Models.Device,
            },
        });
    }

    private async Task InstallModelAsync(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) { return; }
        var modelId = KnownModels.Find(model.Trim())?.Id ?? new ModelId(model.Trim());
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain || Service<MachineId>() is not { Value.Length: > 0 } machine) { return; }

        try
        {
            var device = Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}"));
            await device.Install(modelId);
            var snapshot = await device.Read();
            var info = await TryReadModelCatalogAsync(State.Models, State.Models.DefaultModel);
            await Show(State with
            {
                Models = State.Models with
                {
                    Roles = info.Roles.Length > 0 ? info.Roles : State.Models.Roles,
                    Providers = info.Providers.Length > 0 ? info.Providers : State.Models.Providers,
                    LocalOllamaEndpoint = info.LocalEndpoint,
                    Device = snapshot,
                },
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IDevice.Install failed."); }
    }

    private async Task SetModelsVariableChoiceAsync(string varKey, string? normalized, Func<ModelsBillingSettingsState, string, ModelsBillingSettingsState> apply)
    {
        if (normalized is null) { return; }
        IReadOnlyList<UserVariableEntry> vars = State.Models.Variables ?? [];
        try { vars = (await UserSettings.SetVariable(varKey, normalized)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Skipping {Key} persistence.", varKey);
            vars = SettingsRules.UpsertVariableEntry(vars, varKey, normalized);
        }

        await Show(State with { Models = apply(State.Models with { Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))] }, normalized) });
    }

    private async Task SetSearxngUrlAsync(string rawUrl)
    {
        if (Decision.Check("set-searxng-url", SettingsRules.ValidateSearxngUrlRule(rawUrl)) is { } refused) { await RejectAsync(refused.Rejection); return; }
        await SetModelsVariableChoiceAsync(SettingsControls.WebSearxngUrlVariable, rawUrl.Trim(), (s, v) => s with { WebSearxngUrl = v });
    }

    private async Task SealApiKeysAsync(IReadOnlyDictionary<string, string>? secretRefs)
    {
        var catalog = TryBrainOrNull() is { Value.Length: > 0 } ? ModelCatalog : null;
        if (secretRefs is { Count: > 0 })
        {
            foreach (var (field, secretRef) in secretRefs)
            {
                if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(secretRef)) { continue; }
                var provider = ProviderKeys.FirstOrDefault(k => string.Equals(k.Key, field.Trim(), StringComparison.OrdinalIgnoreCase)).Provider;
                if (!BrainEntries.KeyedProviderIds.Contains(provider ?? "", StringComparer.Ordinal)) { provider = null; }
                if (provider is null || catalog is null) { continue; }
                var unsealed = await TryOpenSecretRefAsync(secretRef, field);
                if (string.IsNullOrWhiteSpace(unsealed)) { continue; }
                try { await catalog.SaveProviderCredential(provider, unsealed); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "SaveProviderCredential failed."); }
            }
        }

        var secrets = await InspectSecretStatusesAsync();
        var info = await TryReadModelCatalogAsync(State.Models, State.Models.DefaultModel);
        await Show(State with
        {
            Models = State.Models with
            {
                SecretStatuses = secrets,
                Roles = info.Roles.Length > 0 ? info.Roles : State.Models.Roles,
                Providers = info.Providers.Length > 0 ? info.Providers : State.Models.Providers,
                LocalOllamaEndpoint = info.LocalEndpoint,
                Device = info.Device ?? State.Models.Device,
            },
        });
    }

    private async Task<(SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device)> TryReadModelCatalogAsync(
        ModelsBillingSettingsState current, string? personModel)
    {
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            return (current.Roles ?? [], current.Providers ?? [], null, current.LocalOllamaEndpoint, current.Device);
        }

        DeviceView? deviceView = null;
        if (Service<MachineId>() is { Value.Length: > 0 } machine)
        {
            try { deviceView = await Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}")).Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IDevice.Read failed."); }
        }

        var ollamaEndpoint = deviceView?.Runtimes.FirstOrDefault(static r => r.Id == RuntimeId.Ollama)?.Endpoint?.ToString();
        var endpoint = !string.IsNullOrWhiteSpace(ollamaEndpoint)
            ? ollamaEndpoint
            : (string.IsNullOrWhiteSpace(current.LocalOllamaEndpoint) ? IntoChatOSNames.LocalOllamaEndpoint : current.LocalOllamaEndpoint);

        try
        {
            if (ModelCatalog is not { } catalog)
            {
                var fb = deviceView is not null
                    ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint)
                    : current.Providers ?? [];
                return (current.Roles ?? [], fb, null, endpoint, deviceView);
            }

            var cards = await catalog.List();
            var avail = (await catalog.Availability()).ToDictionary(static a => a.Model.Value, StringComparer.OrdinalIgnoreCase);
            var roleMap = await catalog.Roles();
            string? autoModel = null;
            try
            {
                var picked = await catalog.Pick(ModelRole.Chat, string.IsNullOrWhiteSpace(personModel) ? null : new ModelId(personModel.Trim()));
                if (!string.IsNullOrWhiteSpace(picked.Value)) { autoModel = picked.Value; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IModelCatalog.Pick optional."); }

            return (SettingsProviderProjection.BuildRoleRows(cards, avail, roleMap, personModel),
                SettingsProviderProjection.BuildProviderRows(cards, avail, deviceView, endpoint), autoModel, endpoint, deviceView);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IModelCatalog optional.");
            var fb = deviceView is not null
                ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint)
                : current.Providers ?? [];
            return (current.Roles ?? [], fb, null, endpoint, deviceView);
        }
    }

    private async Task<ModelsBillingSettingsState> ReadComputeSummaryAsync(ModelsBillingSettingsState baseline)
    {
        try
        {
            if (Compute is not { } computeSlot) { return baseline; }
            var c = await computeSlot.Read();
            var budget = c.MonthlyBudgetMicros > 0 ? c.MonthlyBudgetMicros : ComputeState.DefaultMonthlyBudgetMicros;
            return baseline with
            {
                ComputeSpendUsd = SettingsRules.FormatUsd(c.SpentMicros),
                ComputeBudgetUsd = SettingsRules.FormatUsd(budget),
                MonthlyBudgetMicros = budget,
                ComputeBudgetExceeded = c.BudgetExceeded,
                ComputeRowsSummary = $"{c.Rows.Length} model(s) metered",
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ComputeNeuron optional."); return baseline; }
    }

    private async Task<IReadOnlyDictionary<string, bool>> InspectSecretStatusesAsync()
    {
        string[] configured = [];
        if (Service<IBrainProviderKeyStatus>() is { } status && TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { configured = await status.Configured(brain.Value); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IBrainProviderKeyStatus optional."); }
        }
        return ProviderKeys.ToDictionary(static k => k.Key, k => configured.Contains(k.Provider, StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<(bool Connected, IReadOnlyList<VaultItemSummary> Items)> InspectExternalCredentialVaultsAsync()
    {
        var vaults = (Services?.GetService(typeof(IEnumerable<ICredentialVault>)) as IEnumerable<ICredentialVault>)?.ToArray() ?? [];
        if (vaults.Length == 0) { return (false, []); }
        var items = new List<VaultItemSummary>();
        foreach (var vault in vaults)
        {
            try { items.AddRange(await vault.ListItemsAsync()); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "External ICredentialVault.ListItemsAsync skipped."); }
        }
        return (true, items);
    }

    private async Task<string?> TryOpenSecretRefAsync(string secretRef, string field)
    {
        if (Service<ISecretVaultPort>() is { } port)
        {
            try
            {
                var r = await port.Resolve(new SecretRef { Reference = secretRef.Trim(), Label = field, Status = SecretStatus.Set }, CancellationToken.None);
                if (r.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(r.Value)) { return r.Value.Trim(); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ISecretVaultPort.Resolve failed."); }
        }
        return null;
    }

    private (string? Provider, string? SearxngUrl) ResolveWebSearchSettings(ModelsBillingSettingsState current, IReadOnlyList<UserVariableEntry> variables)
    {
        var configured = Service<IOptions<WebModuleOptions>>()?.Value;
        var provider = configured?.Provider.ToString() ?? current.WebSearchProvider;
        var searxngUrl = configured?.SearxngUrl?.ToString() ?? current.WebSearxngUrl;
        foreach (var entry in variables)
        {
            if (entry.Key == SettingsControls.WebSearchProviderVariable && SettingsControls.TryNormalizeSearchProvider(entry.Value) is { } p) { provider = p; }
            else if (entry.Key == SettingsControls.WebSearxngUrlVariable && !string.IsNullOrWhiteSpace(entry.Value)) { searxngUrl = entry.Value.Trim(); }
        }
        return (provider, searxngUrl);
    }
}
