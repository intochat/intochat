/*
# ModelsSettingsDomain
Bounded AI Models, Providers, Role Assignments, Local Installs, Web Search, API Keys Vault, and Compute Billing domain slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Rules;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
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
    IReadOnlyList<VaultItemSummary>? ExternalVaultItems = null,
    bool IsCloudTopology = false)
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

    [IgnoreExplore]
    public ModelsBillingSettingsState WithUserVariables(string section, string? subPage, UserSettingsState? user)
    {
        var next = this with { Section = section, SubPage = subPage };
        if (user is null) { return next; }
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return next with
        {
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? next.DefaultModel : user.DefaultModel.Trim(),
            Variables = vars,
            AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, next.AllowClientCodeSandbox),
            ReasoningEffort = SettingsControls.TryNormalizeReasoningEffort(vars.FirstOrDefault(v => v.Key == SettingsControls.ReasoningEffortVariable)?.Value) ?? next.ReasoningEffort,
            VoicePersona = SettingsControls.TryNormalizeVoicePersona(vars.FirstOrDefault(v => v.Key == SettingsControls.VoicePersonaVariable)?.Value) ?? next.VoicePersona,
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
        var budget = compute.MonthlyBudgetMicros > 0 ? compute.MonthlyBudgetMicros : ComputeState.DefaultMonthlyBudgetMicros;
        return this with
        {
            ComputeSpendUsd = SettingsRules.FormatUsd(compute.SpentMicros),
            ComputeBudgetUsd = SettingsRules.FormatUsd(budget),
            MonthlyBudgetMicros = budget,
            ComputeBudgetExceeded = compute.BudgetExceeded,
            ComputeRowsSummary = $"{compute.Rows.Length} model(s) metered",
        };
    }
}

public sealed class ModelsSettingsDomain(
    MachineId? machineId = null,
    IBrainProviderKeyStatus? providerKeyStatus = null,
    ISecretVaultPort? secretVaultPort = null,
    IEnumerable<ICredentialVault>? credentialVaults = null,
    IOptions<WebModuleOptions>? webOptions = null,
    global::Microsoft.Extensions.Configuration.IConfiguration? configuration = null)
{
    private readonly ICredentialVault[] _externalVaults = credentialVaults?.ToArray() ?? [];

    public MachineId? MachineId => machineId;

    private bool ResolveIsCloudTopology(ModelsBillingSettingsState current)
    {
        var raw = configuration?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw)
            ? current.IsCloudTopology
            : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
    }

    public async Task<ModelsBillingSettingsState> HydrateAsync(
        SettingsTurn turn, ModelsBillingSettingsState current, string section, string? subPage, UserSettingsState? user, bool resolveAutomaticModel = false)
    {
        var isCloud = ResolveIsCloudTopology(current);
        var next = current.WithUserVariables(section, subPage, user) with { IsCloudTopology = isCloud };
        if (isCloud && user?.Variables?.Any(static v => v.Key == ClientComputeConsentPolicy.SettingsVariableKey) != true)
        {
            next = next with { AllowClientCodeSandbox = false };
        }
        resolveAutomaticModel &= string.IsNullOrWhiteSpace(user?.DefaultModel);

        if (section == "billing") { return await ReadComputeSummaryAsync(turn, next); }
        if (section == "keys")
        {
            var (vaultConnected, vaultItems) = await InspectExternalCredentialVaultsAsync(turn);
            return next with
            {
                SecretStatuses = await InspectSecretStatusesAsync(turn),
                ExternalVaultConnected = vaultConnected,
                ExternalVaultItems = vaultItems,
            };
        }

        var info = await TryReadModelCatalogAsync(turn, next, next.DefaultModel);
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
            next = next with { SecretStatuses = await InspectSecretStatusesAsync(turn), WebSearchProvider = webProvider, WebSearxngUrl = searxngUrl };
        }

        return next;
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetBudgetAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetBudget request)
    {
        var decision = state.Models.ApplyBudgetCap(request.MonthlyBudgetMicros);
        if (decision.IsRefused) { return (state, SettingsActionResult.Refused(decision.Rejection!)); }

        var nextModels = decision.Next!;
        if (turn.OptionalNeuron<ICompute>("compute") is { } compute)
        {
            await compute.SetBudget(request.MonthlyBudgetMicros);
            nextModels = await ReadComputeSummaryAsync(turn, nextModels);
        }

        return (
            state with { Models = nextModels },
            new SettingsActionResult($"Updated monthly compute cap to {nextModels.ComputeBudgetUsd}.", NavigateSection: "billing"));
    }

    public async Task<SettingsAppState> HandleInstallChangedAsync(SettingsTurn turn, SettingsAppState state)
    {
        var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
        return state with { Models = state.Models.WithCatalog(info) };
    }

    public Task<(SettingsAppState? Next, Rejected? Rejection)> HandleSelectionChangedAsync(
        SettingsTurn turn, SettingsAppState state, string? key, string selectedId)
    {
        if (SettingsControls.RoleOf(key) is { } role) { return SetRoleAsync(turn, state, role, selectedId); }
        return key switch
        {
            SettingsControls.AiStackPreset => ApplyAiStackPresetAsync(turn, state, selectedId),
            SettingsControls.WebSearchProvider => SetVariableChoiceAsync(turn, state, SettingsControls.WebSearchProviderVariable, SettingsControls.TryNormalizeSearchProvider(selectedId), static (s, v) => s with { WebSearchProvider = v }),
            SettingsControls.ReasoningEffort => SetVariableChoiceAsync(turn, state, SettingsControls.ReasoningEffortVariable, SettingsControls.TryNormalizeReasoningEffort(selectedId), static (s, v) => s with { ReasoningEffort = v }),
            SettingsControls.VoicePersona => SetVariableChoiceAsync(turn, state, SettingsControls.VoicePersonaVariable, SettingsControls.TryNormalizeVoicePersona(selectedId), static (s, v) => s with { VoicePersona = v }),
            _ => Task.FromResult<(SettingsAppState?, Rejected?)>((null, null)),
        };
    }

    public async Task<SettingsAppState?> InstallModelAsync(SettingsTurn turn, SettingsAppState state, string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) { return null; }
        var modelId = KnownModels.Find(model.Trim())?.Id ?? new ModelId(model.Trim());
        if (turn.BrainId is not { Value.Length: > 0 } brain || machineId is not { Value.Length: > 0 } machine) { return null; }

        try
        {
            var device = turn.Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}"));
            await device.Install(modelId);
            var snapshot = await device.Read();
            var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
            return state with { Models = state.Models.WithCatalog(info, deviceOverride: snapshot) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "IDevice.Install failed.");
            return null;
        }
    }

    public Task<(SettingsAppState? Next, Rejected? Rejection)> SetSearxngUrlAsync(SettingsTurn turn, SettingsAppState state, string rawUrl)
        => Decision.Check("set-searxng-url", SettingsRules.ValidateSearxngUrlRule(rawUrl)) is { } refused
            ? Task.FromResult<(SettingsAppState?, Rejected?)>((null, refused.Rejection))
            : SetVariableChoiceAsync(turn, state, SettingsControls.WebSearxngUrlVariable, rawUrl.Trim(), static (s, v) => s with { WebSearxngUrl = v });

    public async Task<SettingsAppState> SealApiKeysAsync(
        SettingsTurn turn, SettingsAppState state, IReadOnlyDictionary<string, string>? secretRefs)
    {
        var catalog = turn.BrainId is { Value.Length: > 0 } ? turn.OptionalNeuron<IModelCatalog>("main") : null;
        string? status = null;
        if (secretRefs is { Count: > 0 } && catalog is not null)
        {
            var savedCount = 0;
            foreach (var (field, secretRef) in secretRefs)
            {
                if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(secretRef)) { continue; }
                var provider = ProviderCredentialCatalog.All.FirstOrDefault(k => string.Equals(k.SecretName, field.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
                if (provider is null
                    || (!BrainEntries.KeyedProviderIds.Contains(provider, StringComparer.Ordinal)
                        && !BrainEntries.WebSearchKeyIds.Contains(provider, StringComparer.Ordinal)))
                {
                    continue;
                }

                var unsealed = await TryOpenSecretRefAsync(turn, secretRef, field);
                if (string.IsNullOrWhiteSpace(unsealed)) { continue; }
                try
                {
                    await catalog.SaveProviderCredential(provider, unsealed);
                    savedCount++;
                }
                catch (UnauthorizedAccessException ex)
                {
                    turn.Log.LogWarning(ex, "SaveProviderCredential denied for {Provider} (guest or non-owner session).", provider);
                    status = "Save your brain to store durable API keys.";
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    turn.Log.LogWarning(ex, "SaveProviderCredential failed for {Provider}.", provider);
                    status = $"Could not save {provider} API key.";
                }
            }

            if (savedCount > 0 && status is null)
            {
                status = $"Saved {savedCount} API key(s) to Vault.";
            }
        }

        var secrets = await InspectSecretStatusesAsync(turn);
        var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
        return state with
        {
            Status = status ?? state.Status,
            Models = state.Models.WithCatalog(info) with { SecretStatuses = secrets },
        };
    }

    private async Task<(SettingsAppState? Next, Rejected? Rejection)> SetRoleAsync(
        SettingsTurn turn, SettingsAppState state, ModelRole role, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) { return (null, null); }
        var trimmed = modelId.Trim();
        var chosen = new ModelId(trimmed);
        var persisted = false;
        Exception? lastError = null;
        if (turn.BrainId is { Value.Length: > 0 } && turn.OptionalNeuron<IModelCatalog>("main") is { } catalog)
        {
            try { await catalog.SetRole(role, chosen); persisted = true; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                turn.Log.LogWarning(ex, "IModelCatalog.SetRole failed for {Role}={Model}; falling back to IUserSettings.", role, trimmed);
            }
        }
        if (!persisted)
        {
            try { await turn.UserSettings.SetRole(role, chosen); persisted = true; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for {Role}={Model}.", role, trimmed);
            }
        }
        if (!persisted)
        {
            var msg = lastError?.Message is { Length: > 0 } m ? m : "Could not save model role selection.";
            return (null, new Rejected("set-role", ["persistence-failed"], [msg]));
        }

        var nextDefault = role == ModelRole.Chat ? trimmed : state.Models.DefaultModel;
        IReadOnlyList<UserVariableEntry> vars = state.Models.Variables ?? [];
        try { vars = (await turn.UserSettings.SetVariable(SettingsControls.AiStackPresetVariable, SettingsControls.PresetCustom)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "Skipping ai.stack.preset reset on manual role edit.");
            vars = SettingsRules.UpsertVariableEntry(vars, SettingsControls.AiStackPresetVariable, SettingsControls.PresetCustom);
        }

        var info = await TryReadModelCatalogAsync(turn, state.Models, nextDefault);
        var baseRoles = info.Roles.Length > 0 ? info.Roles : (state.Models.Roles is { Length: > 0 } r ? r : SettingsProviderProjection.DefaultRoles(state.Models));
        var nextModels = state.Models.WithCatalog(info) with
        {
            DefaultModel = nextDefault,
            Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))],
            Roles = baseRoles.Select(row => row.Role == role ? row with { Selected = trimmed } : row).ToArray(),
        };
        return (state with { Models = nextModels }, null);
    }

    private async Task<(SettingsAppState? Next, Rejected? Rejection)> ApplyAiStackPresetAsync(
        SettingsTurn turn,
        SettingsAppState state,
        string? presetId)
    {
        var normalized = SettingsControls.TryNormalizeAiStackPreset(presetId);
        if (normalized is null) { return (null, null); }
        if (string.Equals(normalized, SettingsControls.PresetCustom, StringComparison.Ordinal))
        {
            return await SetVariableChoiceAsync(turn, state, SettingsControls.AiStackPresetVariable, normalized, static (s, _) => s);
        }

        var catalog = turn.BrainId is { Value.Length: > 0 } ? turn.OptionalNeuron<IModelCatalog>("main") : null;
        Dictionary<string, bool> readyById = new(StringComparer.OrdinalIgnoreCase);
        if (catalog is not null)
        {
            try
            {
                foreach (var entry in await catalog.Availability())
                {
                    readyById[entry.Model.Value] = entry.Ready;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "IModelCatalog.Availability optional during preset selection.");
            }
        }

        var assignments = ResolvePresetRoleAssignments(normalized, readyById);
        var appliedRoles = new Dictionary<ModelRole, string>();
        Exception? lastError = null;
        foreach (var (role, modelId) in assignments)
        {
            var chosen = new ModelId(modelId);
            var persisted = false;
            if (catalog is not null)
            {
                try { await catalog.SetRole(role, chosen); persisted = true; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                    turn.Log.LogDebug(ex, "IModelCatalog.SetRole failed for preset {Preset} {Role}={Model}; falling back to IUserSettings.", normalized, role, modelId);
                }
            }

            if (!persisted)
            {
                try { await turn.UserSettings.SetRole(role, chosen); persisted = true; }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastError = ex;
                    turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for preset {Preset} {Role}={Model}.", normalized, role, modelId);
                }
            }

            if (persisted)
            {
                appliedRoles[role] = modelId;
            }
        }

        if (appliedRoles.Count == 0 && assignments.Count > 0)
        {
            var msg = lastError?.Message is { Length: > 0 } m ? m : "Could not apply AI stack preset.";
            return (null, new Rejected("set-ai-preset", ["persistence-failed"], [msg]));
        }

        IReadOnlyList<UserVariableEntry> vars = state.Models.Variables ?? [];
        try { vars = (await turn.UserSettings.SetVariable(SettingsControls.AiStackPresetVariable, normalized)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "Skipping {Key} persistence.", SettingsControls.AiStackPresetVariable);
            vars = SettingsRules.UpsertVariableEntry(vars, SettingsControls.AiStackPresetVariable, normalized);
        }

        var nextDefault = appliedRoles.TryGetValue(ModelRole.Chat, out var chatId) ? chatId : state.Models.DefaultModel;
        var info = await TryReadModelCatalogAsync(turn, state.Models, nextDefault);
        var baseRoles = info.Roles.Length > 0 ? info.Roles : (state.Models.Roles is { Length: > 0 } r ? r : SettingsProviderProjection.DefaultRoles(state.Models));
        var nextModels = state.Models.WithCatalog(info) with
        {
            DefaultModel = nextDefault,
            Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))],
            Roles = baseRoles.Select(row => appliedRoles.TryGetValue(row.Role, out var assigned) ? row with { Selected = assigned } : row).ToArray(),
        };
        var label = normalized switch
        {
            SettingsControls.PresetDevDual => "Dev Dual Stack (DeepSeek V4.1 Flash + OpenAI Mini / Luna)",
            SettingsControls.PresetOpenAiCost => "OpenAI Cost-Effective Stack",
            SettingsControls.PresetChineseCost => "Chinese Cost-Effective Stack",
            _ => normalized,
        };
        return (state with { Status = $"Applied AI stack preset: {label}.", Models = nextModels }, null);
    }

    internal static IReadOnlyDictionary<ModelRole, string> ResolvePresetRoleAssignments(
        string presetId,
        IReadOnlyDictionary<string, bool> readyById)
    {
        string Pick(params string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                if (readyById.TryGetValue(candidate, out var ready) && ready)
                {
                    return candidate;
                }
            }

            // None of the candidates is reported ready. Keep the stack's primary (first) provider
            // rather than silently assigning the last, Foundry backup: a Foundry transcription model
            // on an OpenAI-only brain has no endpoint, and Hear then looks present while every call
            // fails. An unconfigured role is caught by readiness before a call.
            return candidates[0];
        }

        var voiceAndEmbed = new Dictionary<ModelRole, string>
        {
            [ModelRole.Talk] = Pick("gpt-realtime", "foundry/gpt-realtime"),
            [ModelRole.Hear] = Pick("gpt-4o-mini-transcribe", "foundry/gpt-4o-mini-transcribe", "foundry/gpt-4o-transcribe"),
            [ModelRole.Speak] = Pick("gpt-4o-mini-tts", "foundry/gpt-4o-mini-tts"),
            [ModelRole.Embed] = Pick("text-embedding-3-small", "foundry/text-embedding-3-small"),
        };

        switch (presetId)
        {
            case SettingsControls.PresetOpenAiCost:
                voiceAndEmbed[ModelRole.Chat] = Pick("gpt-5.4-mini", "foundry/gpt-5.4-mini");
                voiceAndEmbed[ModelRole.Think] = Pick("gpt-5.6-luna", "foundry/o4-mini");
                voiceAndEmbed[ModelRole.Fast] = Pick("gpt-5.4-nano", "foundry/gpt-4o-mini");
                break;
            case SettingsControls.PresetChineseCost:
                voiceAndEmbed[ModelRole.Chat] = Pick("deepseek/deepseek-v4.1-flash", "foundry/DeepSeek-V4.1-Flash");
                voiceAndEmbed[ModelRole.Think] = Pick("moonshotai/kimi-k3.1-pro", "z-ai/glm-5.3", "foundry/Kimi-K3.1-Pro");
                voiceAndEmbed[ModelRole.Fast] = Pick("z-ai/glm-5.3-flash", "minimax/minimax-m3.1-flash", "foundry/DeepSeek-V4.1-Flash");
                break;
            default:
                // Dev Dual Stack: DeepSeek V4.1 Flash for fast/cheap chat + OpenAI Luna / o4-mini for deep reasoning + Nano / 4o-mini for fast routing.
                voiceAndEmbed[ModelRole.Chat] = Pick("foundry/DeepSeek-V4.1-Flash", "deepseek/deepseek-v4.1-flash");
                voiceAndEmbed[ModelRole.Think] = Pick("gpt-5.6-luna", "foundry/o4-mini", "foundry/Kimi-K3.1-Pro");
                voiceAndEmbed[ModelRole.Fast] = Pick("gpt-5.4-nano", "foundry/gpt-4o-mini", "foundry/DeepSeek-V4.1-Flash");
                break;
        }

        return voiceAndEmbed;
    }

    private static async Task<(SettingsAppState? Next, Rejected? Rejection)> SetVariableChoiceAsync(
        SettingsTurn turn,
        SettingsAppState state,
        string varKey,
        string? normalized,
        Func<ModelsBillingSettingsState, string, ModelsBillingSettingsState> apply)
    {
        if (normalized is null) { return (null, null); }
        IReadOnlyList<UserVariableEntry> vars = state.Models.Variables ?? [];
        try { vars = (await turn.UserSettings.SetVariable(varKey, normalized)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "Skipping {Key} persistence.", varKey);
            vars = SettingsRules.UpsertVariableEntry(vars, varKey, normalized);
        }

        return (state with { Models = apply(state.Models with { Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))] }, normalized) }, null);
    }

    private async Task<(SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device)> TryReadModelCatalogAsync(
        SettingsTurn turn, ModelsBillingSettingsState current, string? personModel)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (current.Roles ?? [], current.Providers ?? [], null, current.LocalOllamaEndpoint, current.Device);
        }

        DeviceView? deviceView = null;
        if (machineId is { Value.Length: > 0 } machine)
        {
            try { deviceView = await turn.Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}")).Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IDevice.Read failed."); }
        }

        var ollamaEndpoint = deviceView?.Runtimes.FirstOrDefault(static r => r.Id == RuntimeId.Ollama)?.Endpoint?.ToString();
        var endpoint = !string.IsNullOrWhiteSpace(ollamaEndpoint)
            ? ollamaEndpoint
            : (string.IsNullOrWhiteSpace(current.LocalOllamaEndpoint) ? IntoChatOSNames.LocalOllamaEndpoint : current.LocalOllamaEndpoint);

        try
        {
            if (turn.OptionalNeuron<IModelCatalog>("main") is not { } catalog)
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
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IModelCatalog.Pick optional."); }

            return (SettingsProviderProjection.BuildRoleRows(cards, avail, roleMap, personModel),
                SettingsProviderProjection.BuildProviderRows(cards, avail, deviceView, endpoint, current.IsCloudTopology), autoModel, endpoint, deviceView);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "IModelCatalog optional.");
            var fb = deviceView is not null
                ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint, current.IsCloudTopology)
                : current.Providers ?? [];
            return (current.Roles ?? [], fb, null, endpoint, deviceView);
        }
    }

    private static async Task<ModelsBillingSettingsState> ReadComputeSummaryAsync(SettingsTurn turn, ModelsBillingSettingsState baseline)
    {
        try
        {
            return turn.OptionalNeuron<ICompute>("compute") is { } computeSlot
                ? baseline.WithCompute(await computeSlot.Read())
                : baseline;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "ComputeNeuron optional."); return baseline; }
    }

    private async Task<IReadOnlyDictionary<string, bool>> InspectSecretStatusesAsync(SettingsTurn turn)
    {
        string[] configured = [];
        if (providerKeyStatus is not null && turn.BrainId is { Value.Length: > 0 } brain)
        {
            try { configured = await providerKeyStatus.Configured(brain.Value); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IBrainProviderKeyStatus optional."); }
        }
        return ProviderCredentialCatalog.All.ToDictionary(static k => k.SecretName, k => configured.Contains(k.Id, StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<(bool Connected, IReadOnlyList<VaultItemSummary> Items)> InspectExternalCredentialVaultsAsync(SettingsTurn turn)
    {
        if (_externalVaults.Length == 0) { return (false, []); }
        var items = new List<VaultItemSummary>();
        foreach (var vault in _externalVaults)
        {
            try { items.AddRange(await vault.ListItemsAsync()); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "External ICredentialVault.ListItemsAsync skipped."); }
        }
        return (true, items);
    }

    private async Task<string?> TryOpenSecretRefAsync(SettingsTurn turn, string secretRef, string field)
    {
        if (secretVaultPort is null) { return null; }
        try
        {
            var r = await secretVaultPort.Resolve(new SecretRef { Reference = secretRef.Trim(), Label = field, Status = SecretStatus.Set }, CancellationToken.None);
            if (r.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(r.Value)) { return r.Value.Trim(); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "ISecretVaultPort.Resolve failed."); }
        return null;
    }

    private (string? Provider, string? SearxngUrl) ResolveWebSearchSettings(ModelsBillingSettingsState current, IReadOnlyList<UserVariableEntry> variables)
    {
        var configured = webOptions?.Value;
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
