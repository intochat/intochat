/*
# AiSettingsDomain
Bounded AI Models, Providers, Role Assignments, Local Installs, Web Search, API Keys Vault, and Compute Billing domain slice.
*/
using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed class ModelsSettingsDomain(
    MachineId? machineId = null,
    IBrainProviderKeyStatus? providerKeyStatus = null,
    ISecretVaultPort? secretVaultPort = null,
    IEnumerable<ICredentialVault>? credentialVaults = null,
    IOptions<WebModuleOptions>? webOptions = null,
    IConfiguration? configuration = null,
    IConnectionSecretBinder? secretBinder = null)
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
        var next = current.WithUserVariables(user) with { IsCloudTopology = isCloud };
        if (isCloud && user?.Variables?.Any(static v => v.Key == ClientComputeConsentPolicy.SettingsVariableKey) != true)
        {
            next = next with { AllowClientCodeSandbox = false };
        }
        resolveAutomaticModel &= string.IsNullOrWhiteSpace(user?.DefaultModel);

        if (section == "billing") { return await ReadComputeSummaryAsync(turn, next); }
        if (section is "keys" or VaultSection.SectionId)
        {
            return next with
            {
                SecretStatuses = await InspectSecretStatusesAsync(turn),
                ExternalVaults = await InspectExternalCredentialVaultsAsync(turn),
            };
        }

        var info = await TryReadModelCatalogAsync(turn, next, next.DefaultModel);
        var nodes = await ReadInferenceNodesAsync(turn);
        var secretStatuses = await InspectSecretStatusesAsync(turn);
        next = next with
        {
            DefaultModel = resolveAutomaticModel && !string.IsNullOrWhiteSpace(info.AutomaticModel) ? info.AutomaticModel : next.DefaultModel,
            Roles = info.Roles,
            Providers = info.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device,
            InferenceNodes = nodes,
            SecretStatuses = secretStatuses,
        };
        if (string.Equals(subPage, "web-tools", StringComparison.OrdinalIgnoreCase))
        {
            var (webProvider, searxngUrl) = ResolveWebSearchSettings(next, next.Variables ?? []);
            next = next with { WebSearchProvider = webProvider, WebSearxngUrl = searxngUrl };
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
            new SettingsActionResult(
                nextModels.MonthlyBudgetMicros > 0
                    ? $"Updated monthly compute cap to {nextModels.ComputeBudgetUsd}."
                    : "Monthly compute cap inherits the deployment budget.",
                NavigateSection: "billing"));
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
        var nodes = await ReadInferenceNodesAsync(turn);
        return state with
        {
            Status = status ?? state.Status,
            Models = state.Models.WithCatalog(info) with { SecretStatuses = secrets, InferenceNodes = nodes },
        };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectInferenceNodeAsync(
        SettingsTurn turn,
        SettingsAppState state,
        Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["brain_required"], ["A signed-in brain is required to connect an inference server."])));
        }

        string Val(string k) => submitted.Values is not null && submitted.Values.TryGetValue(k, out var v) ? v?.Trim() ?? string.Empty : string.Empty;
        var rawSlug = Val("name");
        var title = Val("title");
        var url = Val("url");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) || parsedUri.Scheme is not ("http" or "https"))
        {
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["invalid_url"], ["Enter an absolute http:// or https:// endpoint (e.g. http://dgx-spark:8000/v1)."])));
        }

        var slug = NormalizeSlug(string.IsNullOrWhiteSpace(rawSlug) ? parsedUri.Host : rawSlug);
        var displayTitle = string.IsNullOrWhiteSpace(title) ? slug : title;
        var secretRef = submitted.SecretRefs is not null && submitted.SecretRefs.TryGetValue("token", out var sr) && !string.IsNullOrWhiteSpace(sr)
            ? sr.Trim()
            : null;

        try
        {
            var key = DigitalBrain.Capabilities.Connections.ConnectionKeys.For(brain.Value, IInferenceConnection.ConnectorId, slug);
            if (secretRef is not null && secretBinder is not null)
            {
                await secretBinder.BindBearerEndpointAsync(brain, IInferenceConnection.ConnectorId, key, url, displayTitle, secretRef, probe: true);
            }
            else
            {
                await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, slug))
                    .ConfigureNode(new InferenceNodeConfig(url, displayTitle, InferenceNodeKind.RemoteCluster));
            }

            var nodes = await ReadInferenceNodesAsync(turn);
            var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
            var nextModels = state.Models.WithCatalog(info) with { InferenceNodes = nodes };
            return (
                state with { Sheet = null, Models = nextModels },
                new SettingsActionResult($"Connected inference node '{displayTitle}'.", NavigateSection: "models"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Connecting inference node '{Slug}' at '{Url}' failed.", slug, url);
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["probe_failed"], [$"Could not connect '{displayTitle}': {ex.Message}"])));
        }
    }

    private static string NormalizeSlug(string raw)
    {
        var chars = raw.Trim().ToLowerInvariant()
            .Select(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length == 0 ? "dgx-spark" : (slug.Length > 32 ? slug[..32].TrimEnd('-') : slug);
    }

    private static async Task<InferenceNodeView[]> ReadInferenceNodesAsync(SettingsTurn turn)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain || turn.OptionalNeuron<IConnectionCatalog>("main") is not { } catalog)
        {
            return [];
        }

        try
        {
            var view = await catalog.Project();
            var rows = (view.Rows ?? [])
                .Where(static r => string.Equals(r.ConnectorId, IInferenceConnection.ConnectorId, StringComparison.Ordinal))
                .ToArray();
            if (rows.Length == 0)
            {
                return [];
            }

            var list = new List<InferenceNodeView>(rows.Length);
            foreach (var row in rows)
            {
                var node = await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, row.ConnectionId)).ReadNode();
                list.Add(node);
            }
            return [.. list];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "Reading IInferenceConnection nodes optional in Settings.");
            return [];
        }
    }

    private async Task<(SettingsAppState? Next, Rejected? Rejection)> SetRoleAsync(
        SettingsTurn turn, SettingsAppState state, ModelRole role, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) { return (null, null); }
        var trimmed = modelId.Trim();
        var chosen = new ModelId(trimmed);
        try
        {
            await turn.UserSettings.SetRole(role, chosen);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for {Role}={Model}.", role, trimmed);
            var msg = ex.Message is { Length: > 0 } m ? m : "Could not save model role selection.";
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
            try
            {
                await turn.UserSettings.SetRole(role, new ModelId(modelId));
                appliedRoles[role] = modelId;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for preset {Preset} {Role}={Model}.", normalized, role, modelId);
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
            SettingsControls.PresetChineseCost => ModelPreset.ChineseHybridDefault.DisplayName,
            SettingsControls.PresetDevDual => ModelPreset.DevDual.DisplayName,
            SettingsControls.PresetOpenAiCost => ModelPreset.OpenAiCost.DisplayName,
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

            // None of the candidates is reported ready. Keep the stack's primary (first) provider.
            return candidates[0];
        }

        // Presets choose the working roles only. Voice (Hear/Speak/Talk) is owned by the
        // deployment and one probe-verified brain override; a preset must never rewrite it.
        var roles = new Dictionary<ModelRole, string>
        {
            [ModelRole.Embed] = Pick(KnownModels.FoundryTextEmbedding3Small.Id.Value, "text-embedding-3-small"),
        };

        switch (presetId)
        {
            case SettingsControls.PresetOpenAiCost:
                roles[ModelRole.Chat] = Pick("gpt-5.4-mini", KnownModels.FoundryGpt54Mini.Id.Value);
                roles[ModelRole.Think] = Pick("gpt-5.6-luna", KnownModels.FoundryKimiK31Pro.Id.Value);
                roles[ModelRole.Fast] = Pick("gpt-5.4-nano", KnownModels.FoundryGpt54Mini.Id.Value);
                break;
            case SettingsControls.PresetChineseCost:
                // Zero-key Azure AI Foundry Chinese models first so every user works out of the box,
                // with OpenRouter BYOK fallback when the brain has OpenRouter configured instead of Foundry.
                roles[ModelRole.Chat] = Pick(KnownModels.FoundryDeepSeekV41Flash.Id.Value, "deepseek/deepseek-v4.1-flash");
                roles[ModelRole.Think] = Pick(KnownModels.FoundryKimiK31Pro.Id.Value, "moonshotai/kimi-k3.1-pro", "z-ai/glm-5.3");
                roles[ModelRole.Fast] = Pick(KnownModels.FoundryDeepSeekV32.Id.Value, "z-ai/glm-5.3-flash", "minimax/minimax-m3.1-flash", KnownModels.FoundryDeepSeekV41Flash.Id.Value);
                break;
            default:
                // Dev Dual Stack: DeepSeek V4.1 Flash for chat + OpenAI Luna / Foundry Kimi K3.1 Pro for deep reasoning + Nano / GPT-5.4 Mini for fast routing.
                roles[ModelRole.Chat] = Pick(KnownModels.FoundryDeepSeekV41Flash.Id.Value, "deepseek/deepseek-v4.1-flash");
                roles[ModelRole.Think] = Pick("gpt-5.6-luna", KnownModels.FoundryKimiK31Pro.Id.Value);
                roles[ModelRole.Fast] = Pick("gpt-5.4-nano", KnownModels.FoundryGpt54Mini.Id.Value, KnownModels.FoundryDeepSeekV32.Id.Value);
                break;
        }

        return roles;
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
                var fallback = deviceView is not null
                    ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint)
                    : current.Providers ?? [];
                return (current.Roles ?? [], fallback, null, endpoint, deviceView);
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
            var fallback = deviceView is not null
                ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint, current.IsCloudTopology)
                : current.Providers ?? [];
            return (current.Roles ?? [], fallback, null, endpoint, deviceView);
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

    private async Task<IReadOnlyList<CredentialVaultStatus>> InspectExternalCredentialVaultsAsync(SettingsTurn turn)
    {
        var statuses = new List<CredentialVaultStatus>(CredentialVaultProviders.All.Count);
        foreach (var provider in CredentialVaultProviders.All)
        {
            var vault = _externalVaults.FirstOrDefault(candidate => candidate.Provider == provider.Provider);
            if (vault is null)
            {
                statuses.Add(new CredentialVaultStatus(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, Connected: false, []));
                continue;
            }

            try
            {
                statuses.Add(new CredentialVaultStatus(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, Connected: true, await vault.ListItemsAsync()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogWarning(ex, "External credential vault {Provider} is linked but unreadable; its items are hidden.", provider.Provider);
                statuses.Add(new CredentialVaultStatus(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, Connected: false, []));
            }
        }

        return statuses;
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
