using IntoChat.Capabilities.Connections.Catalog;
using IntoChat.Capabilities.Secrets;
using IntoChat.Rules;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Host.Configuration;
using IntoChat.Modules.AI.Connections;
using IntoChat.Host.Orleans;
using IntoChat.Host.Vault;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Flutter.Compute;
using Microsoft.Extensions.Logging;

namespace IntoChat.Apps.Settings.Sections;

public sealed partial class ModelsSettingsDomain
{
    private static async Task<InferenceNodeView[]> ReadInferenceNodesAsync(SettingsTurn turn)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain || turn.OptionalNeuron<IConnectionCatalog>("main") is not { } catalog) { return []; }
        try
        {
            var rows = ((await catalog.Project()).Rows ?? []).Where(static r => string.Equals(r.ConnectorId, IInferenceConnection.ConnectorId, StringComparison.Ordinal)).ToArray();
            if (rows.Length == 0) { return []; }
            var list = new List<InferenceNodeView>(rows.Length);
            foreach (var row in rows) { list.Add(await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, row.ConnectionId)).ReadNode()); }
            return [.. list];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Reading IInferenceConnection nodes optional."); return []; }
    }

    private async Task<(SettingsAppState? Next, Rejected? Rejection)> SetRoleAsync(SettingsTurn turn, SettingsAppState state, ModelRole role, string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) { return (null, null); }
        var trimmed = modelId.Trim();
        try { await turn.UserSettings.SetRole(role, new ModelId(trimmed)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for {Role}={Model}.", role, trimmed);
            return (null, new Rejected("set-role", ["persistence-failed"], [ex.Message is { Length: > 0 } m ? m : "Could not save model role selection."]));
        }

        var nextDefault = role == ModelRole.Chat ? trimmed : state.Models.DefaultModel;
        var vars = await SaveAiPresetVariableAsync(turn, state.Models.Variables ?? [], SettingsControls.PresetCustom);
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

    private async Task<(SettingsAppState? Next, Rejected? Rejection)> ApplyAiStackPresetAsync(SettingsTurn turn, SettingsAppState state, string? presetId)
    {
        var normalized = SettingsControls.TryNormalizeAiStackPreset(presetId);
        if (normalized is null) { return (null, null); }
        if (string.Equals(normalized, SettingsControls.PresetCustom, StringComparison.Ordinal))
        {
            return await SetVariableChoiceAsync(turn, state, SettingsControls.AiStackPresetVariable, normalized, static (s, _) => s);
        }

        var readyById = await ReadAvailabilityMapAsync(turn);
        var assignments = ResolvePresetRoleAssignments(normalized, readyById);
        var (appliedRoles, lastError) = await ApplyPresetRolesAsync(turn, normalized, assignments);
        if (appliedRoles.Count == 0 && assignments.Count > 0)
        {
            return (null, new Rejected("set-ai-preset", ["persistence-failed"], [lastError?.Message is { Length: > 0 } m ? m : "Could not apply AI stack preset."]));
        }

        var vars = await SaveAiPresetVariableAsync(turn, state.Models.Variables ?? [], normalized);
        var nextDefault = appliedRoles.TryGetValue(ModelRole.Chat, out var chatId) ? chatId : state.Models.DefaultModel;
        var info = await TryReadModelCatalogAsync(turn, state.Models, nextDefault);
        var baseRoles = info.Roles.Length > 0 ? info.Roles : (state.Models.Roles is { Length: > 0 } r ? r : SettingsProviderProjection.DefaultRoles(state.Models));
        var nextModels = state.Models.WithCatalog(info) with
        {
            DefaultModel = nextDefault,
            Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))],
            Roles = baseRoles.Select(row => appliedRoles.TryGetValue(row.Role, out var assigned) ? row with { Selected = assigned } : row).ToArray(),
        };
        var label = normalized switch { SettingsControls.PresetChineseCost => ModelPreset.ChineseHybridDefault.DisplayName, SettingsControls.PresetDevDual => ModelPreset.DevDual.DisplayName, SettingsControls.PresetOpenAiCost => ModelPreset.OpenAiCost.DisplayName, _ => normalized };
        return (state with { Status = $"Applied AI stack preset: {label}.", Models = nextModels }, null);
    }

    private static async Task<Dictionary<string, bool>> ReadAvailabilityMapAsync(SettingsTurn turn)
    {
        var ready = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        if (turn.BrainId is { Value.Length: > 0 } && turn.OptionalNeuron<IModelCatalog>("main") is { } catalog)
        {
            try { foreach (var entry in await catalog.Availability()) { ready[entry.Model.Value] = entry.Ready; } }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IModelCatalog.Availability optional during preset selection."); }
        }

        return ready;
    }

    private static async Task<(Dictionary<ModelRole, string> Applied, Exception? LastError)> ApplyPresetRolesAsync(
        SettingsTurn turn, string presetId, IReadOnlyDictionary<ModelRole, string> assignments)
    {
        var applied = new Dictionary<ModelRole, string>();
        Exception? lastError = null;
        foreach (var (role, modelId) in assignments)
        {
            try { await turn.UserSettings.SetRole(role, new ModelId(modelId)); applied[role] = modelId; }
            catch (Exception ex) when (ex is not OperationCanceledException) { lastError = ex; turn.Log.LogWarning(ex, "IUserSettings.SetRole failed for preset {Preset} {Role}={Model}.", presetId, role, modelId); }
        }

        return (applied, lastError);
    }

    private static async Task<IReadOnlyList<UserVariableEntry>> SaveAiPresetVariableAsync(SettingsTurn turn, IReadOnlyList<UserVariableEntry> vars, string value)
    {
        try { return (await turn.UserSettings.SetVariable(SettingsControls.AiStackPresetVariable, value)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping {Key} persistence.", SettingsControls.AiStackPresetVariable); return SettingsRules.UpsertVariableEntry(vars, SettingsControls.AiStackPresetVariable, value); }
    }

    internal static IReadOnlyDictionary<ModelRole, string> ResolvePresetRoleAssignments(string presetId, IReadOnlyDictionary<string, bool> readyById)
    {
        string Pick(params string[] candidates) => candidates.FirstOrDefault(c => readyById.TryGetValue(c, out var ok) && ok) ?? candidates[0];
        var roles = new Dictionary<ModelRole, string> { [ModelRole.Embed] = Pick(KnownModels.FoundryTextEmbedding3Small.Id.Value, "text-embedding-3-small") };
        switch (presetId)
        {
            case SettingsControls.PresetOpenAiCost:
                roles[ModelRole.Chat] = Pick("gpt-5.4-mini", KnownModels.FoundryGpt54Mini.Id.Value);
                roles[ModelRole.Think] = Pick("gpt-5.6-luna", KnownModels.FoundryKimiK31Pro.Id.Value);
                roles[ModelRole.Fast] = Pick("gpt-5.4-nano", KnownModels.FoundryGpt54Mini.Id.Value);
                break;
            case SettingsControls.PresetChineseCost:
                roles[ModelRole.Chat] = Pick(KnownModels.FoundryDeepSeekV41Flash.Id.Value, "deepseek/deepseek-v4.1-flash");
                roles[ModelRole.Think] = Pick(KnownModels.FoundryKimiK31Pro.Id.Value, "moonshotai/kimi-k3.1-pro", "z-ai/glm-5.3");
                roles[ModelRole.Fast] = Pick(KnownModels.FoundryDeepSeekV32.Id.Value, "z-ai/glm-5.3-flash", "minimax/minimax-m3.1-flash", KnownModels.FoundryDeepSeekV41Flash.Id.Value);
                break;
            default:
                roles[ModelRole.Chat] = Pick(KnownModels.FoundryDeepSeekV41Flash.Id.Value, "deepseek/deepseek-v4.1-flash");
                roles[ModelRole.Think] = Pick("gpt-5.6-luna", KnownModels.FoundryKimiK31Pro.Id.Value);
                roles[ModelRole.Fast] = Pick("gpt-5.4-nano", KnownModels.FoundryGpt54Mini.Id.Value, KnownModels.FoundryDeepSeekV32.Id.Value);
                break;
        }

        return roles;
    }

    private static async Task<(SettingsAppState? Next, Rejected? Rejection)> SetVariableChoiceAsync(
        SettingsTurn turn, SettingsAppState state, string varKey, string? normalized, Func<ModelsBillingSettingsState, string, ModelsBillingSettingsState> apply)
    {
        if (normalized is null) { return (null, null); }
        var vars = state.Models.Variables ?? [];
        try { vars = (await turn.UserSettings.SetVariable(varKey, normalized)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping {Key} persistence.", varKey); vars = SettingsRules.UpsertVariableEntry(vars, varKey, normalized); }
        return (state with { Models = apply(state.Models with { Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))] }, normalized) }, null);
    }

    private async Task<(SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device)> TryReadModelCatalogAsync(
        SettingsTurn turn, ModelsBillingSettingsState current, string? personModel)
    {
        if (turn.BrainId is not { Value.Length: > 0 } brain) { return (current.Roles ?? [], current.Providers ?? [], null, current.LocalOllamaEndpoint, current.Device); }
        DeviceView? deviceView = null;
        if (machineId is { Value.Length: > 0 } machine)
        {
            try { deviceView = await turn.Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}")).Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IDevice.Read failed."); }
        }

        var ollamaEndpoint = deviceView?.Runtimes.FirstOrDefault(static r => r.Id == RuntimeId.Ollama)?.Endpoint?.ToString();
        var endpoint = !string.IsNullOrWhiteSpace(ollamaEndpoint) ? ollamaEndpoint : (string.IsNullOrWhiteSpace(current.LocalOllamaEndpoint) ? IntoChatOSNames.LocalOllamaEndpoint : current.LocalOllamaEndpoint);
        try
        {
            if (turn.OptionalNeuron<IModelCatalog>("main") is not { } catalog)
            {
                var fb = deviceView is not null ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint) : current.Providers ?? [];
                return (current.Roles ?? [], fb, null, endpoint, deviceView);
            }

            var cards = await catalog.List();
            var avail = (await catalog.Availability()).ToDictionary(static a => a.Model.Value, StringComparer.OrdinalIgnoreCase);
            var roleMap = await catalog.Roles();
            string? autoModel = null;
            try { var picked = await catalog.Pick(ModelRole.Chat, string.IsNullOrWhiteSpace(personModel) ? null : new ModelId(personModel.Trim())); if (!string.IsNullOrWhiteSpace(picked.Value)) { autoModel = picked.Value; } }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IModelCatalog.Pick optional."); }

            return (SettingsProviderProjection.BuildRoleRows(cards, avail, roleMap, personModel),
                SettingsProviderProjection.BuildProviderRows(cards, avail, deviceView, endpoint, current.IsCloudTopology), autoModel, endpoint, deviceView);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogDebug(ex, "IModelCatalog optional.");
            var fb = deviceView is not null ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint, current.IsCloudTopology) : current.Providers ?? [];
            return (current.Roles ?? [], fb, null, endpoint, deviceView);
        }
    }

    private static async Task<ModelsBillingSettingsState> ReadComputeSummaryAsync(SettingsTurn turn, ModelsBillingSettingsState baseline)
        => await turn.ReadOptionalAsync<ICompute, ComputeState>("compute", static c => c.Read(), "ComputeNeuron") is { } compute
            ? baseline.WithCompute(compute) : baseline;

    private async Task<IReadOnlyDictionary<string, bool>> InspectSecretStatusesAsync(SettingsTurn turn)
    {
        HashSet<string> configured = new(StringComparer.Ordinal);
        if (services is not null && turn.BrainId is { Value.Length: > 0 } brain)
        {
            try
            {
                var secrets = await SiloNeurons.Get<IVault>(services, IVault.ForBrain(brain.Value)).List();
                foreach (var secret in secrets)
                {
                    if (secret.Name.StartsWith("provider:", StringComparison.Ordinal))
                    {
                        configured.Add(secret.Name["provider:".Length..]);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IVault.List optional."); }
        }

        return ProviderCredentialCatalog.All.ToDictionary(static k => k.SecretName, k => configured.Contains(k.Id), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<IReadOnlyList<CredentialVaultStatus>> InspectExternalCredentialVaultsAsync(SettingsTurn turn)
    {
        var statuses = new List<CredentialVaultStatus>(CredentialVaultProviders.All.Count);
        foreach (var provider in CredentialVaultProviders.All)
        {
            var vault = _externalVaults.FirstOrDefault(candidate => candidate.Provider == provider.Provider);
            if (vault is null) { statuses.Add(new(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, false, [])); continue; }
            try { statuses.Add(new(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, true, await vault.ListItemsAsync())); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogWarning(ex, "External credential vault {Provider} is linked but unreadable; its items are hidden.", provider.Provider);
                statuses.Add(new(provider.Provider, provider.Title, provider.ConfigSection, provider.Scheme, provider.Detail, false, []));
            }
        }

        return statuses;
    }

    private async Task<string?> TryOpenSecretRefAsync(SettingsTurn turn, string secretRef, string field)
    {
        if (secretVaultPort is null) { return null; }
        try { var r = await secretVaultPort.Resolve(new SecretRef { Reference = secretRef.Trim(), Label = field, Status = SecretStatus.Set }, CancellationToken.None); return r.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(r.Value) ? r.Value.Trim() : null; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "ISecretVaultPort.Resolve failed."); return null; }
    }

    private (string? Provider, string? SearxngUrl) ResolveWebSearchSettings(ModelsBillingSettingsState current, IReadOnlyList<UserVariableEntry> variables)
    {
        var provider = SettingsControls.TryNormalizeSearchProvider(configuration?["IntoChatOS:Web:Provider"]) ?? current.WebSearchProvider;
        var searxngUrl = !string.IsNullOrWhiteSpace(configuration?["IntoChatOS:Web:SearxngUrl"]) ? configuration["IntoChatOS:Web:SearxngUrl"]!.Trim() : current.WebSearxngUrl;
        foreach (var entry in variables)
        {
            if (entry.Key == SettingsControls.WebSearchProviderVariable && SettingsControls.TryNormalizeSearchProvider(entry.Value) is { } p) { provider = p; }
            else if (entry.Key == SettingsControls.WebSearxngUrlVariable && !string.IsNullOrWhiteSpace(entry.Value)) { searxngUrl = entry.Value.Trim(); }
        }
        return (provider, searxngUrl);
    }
}
