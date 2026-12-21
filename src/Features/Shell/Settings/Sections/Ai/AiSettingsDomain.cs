using DigitalBrain;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Rules;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed partial class ModelsSettingsDomain(
    MachineId? machineId = null,
    IBrainProviderKeyStatus? providerKeyStatus = null,
    ISecretVaultPort? secretVaultPort = null,
    IEnumerable<ICredentialVault>? credentialVaults = null,
    IConfiguration? configuration = null,
    IConnectionSecretBinder? secretBinder = null)
{
    private readonly ICredentialVault[] _externalVaults = credentialVaults?.ToArray() ?? [];
    public MachineId? MachineId => machineId;

    private bool ResolveIsCloudTopology(ModelsBillingSettingsState current)
    {
        var raw = configuration?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw) ? current.IsCloudTopology : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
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

        if (section == "billing")
        {
            var summary = await ReadComputeSummaryAsync(turn, next);
            return await CloudBillingSyncClient.TrySyncIfConfiguredAsync(configuration, summary, CancellationToken.None);
        }
        if (section is "keys" or VaultSection.SectionId)
        {
            return next with { SecretStatuses = await InspectSecretStatusesAsync(turn), ExternalVaults = await InspectExternalCredentialVaultsAsync(turn) };
        }

        return await HydrateCatalogAndNodesAsync(turn, next, subPage, user, resolveAutomaticModel);
    }

    private async Task<ModelsBillingSettingsState> HydrateCatalogAndNodesAsync(
        SettingsTurn turn, ModelsBillingSettingsState next, string? subPage, UserSettingsState? user, bool resolveAutomaticModel)
    {
        var info = await TryReadModelCatalogAsync(turn, next, next.DefaultModel);
        var applyAuto = resolveAutomaticModel && string.IsNullOrWhiteSpace(user?.DefaultModel) && !string.IsNullOrWhiteSpace(info.AutomaticModel);
        next = next with
        {
            DefaultModel = applyAuto ? info.AutomaticModel! : next.DefaultModel,
            Roles = info.Roles,
            Providers = info.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device,
            InferenceNodes = await ReadInferenceNodesAsync(turn),
            SecretStatuses = await InspectSecretStatusesAsync(turn),
        };
        if (!string.Equals(subPage, "web-tools", StringComparison.OrdinalIgnoreCase)) { return next; }
        var (webProvider, searxngUrl) = ResolveWebSearchSettings(next, next.Variables ?? []);
        return next with { WebSearchProvider = webProvider, WebSearxngUrl = searxngUrl };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetBudgetAsync(SettingsTurn turn, SettingsAppState state, SettingsSetBudget request)
    {
        var decision = state.Models.ApplyBudgetCap(request.MonthlyBudgetMicros);
        if (decision.IsRefused) { return (state, SettingsActionResult.Refused(decision.Rejection!)); }

        var nextModels = decision.Next!;
        if (turn.OptionalNeuron<ICompute>("compute") is { } compute)
        {
            await compute.SetBudget(request.MonthlyBudgetMicros);
            nextModels = await ReadComputeSummaryAsync(turn, nextModels);
        }

        var status = nextModels.MonthlyBudgetMicros > 0
            ? $"Updated monthly compute cap to {nextModels.ComputeBudgetUsd}."
            : "Monthly compute cap inherits the deployment budget.";
        return (state with { Models = nextModels }, new SettingsActionResult(status, NavigateSection: "billing"));
    }

    public async Task<SettingsAppState> HandleInstallChangedAsync(SettingsTurn turn, SettingsAppState state)
        => state with { Models = state.Models.WithCatalog(await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel)) };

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

    public Task<SettingsAppState?> InstallModelAsync(SettingsTurn turn, SettingsAppState state, string? model)
        => InvokeDeviceQueueActionAsync(turn, state, model, static (device, id) => device.Install(id), "IDevice.Install failed.");

    public Task<SettingsAppState?> PauseModelAsync(SettingsTurn turn, SettingsAppState state, string? model)
        => InvokeDeviceQueueActionAsync(turn, state, model, static (device, id) => device.Pause(id), "IDevice.Pause failed.");

    public Task<SettingsAppState?> ResumeModelAsync(SettingsTurn turn, SettingsAppState state, string? model)
        => InvokeDeviceQueueActionAsync(turn, state, model, static (device, id) => device.Resume(id), "IDevice.Resume failed.");

    public Task<SettingsAppState?> CancelModelAsync(SettingsTurn turn, SettingsAppState state, string? model)
        => InvokeDeviceQueueActionAsync(turn, state, model, static (device, id) => device.Cancel(id), "IDevice.Cancel failed.");

    public Task<(SettingsAppState? Next, Rejected? Rejection)> BindModelRoleAsync(SettingsTurn turn, SettingsAppState state, string roleName, string? modelId)
        => Enum.TryParse<ModelRole>(roleName, ignoreCase: true, out var role)
            ? SetRoleAsync(turn, state, role, modelId)
            : Task.FromResult<(SettingsAppState?, Rejected?)>((null, null));

    private async Task<SettingsAppState?> InvokeDeviceQueueActionAsync(
        SettingsTurn turn, SettingsAppState state, string? model, Func<IDevice, ModelId, Task> action, string errorLog)
    {
        if (string.IsNullOrWhiteSpace(model) || turn.BrainId is not { Value.Length: > 0 } brain || machineId is not { Value.Length: > 0 } machine) { return null; }
        var modelId = KnownModels.Find(model.Trim())?.Id ?? new ModelId(model.Trim());
        try
        {
            var device = turn.Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}"));
            await action(device, modelId);
            var snapshot = await device.Read();
            return state with { Models = state.Models.WithCatalog(await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel), deviceOverride: snapshot) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, errorLog); return null; }
    }

    public Task<(SettingsAppState? Next, Rejected? Rejection)> SetSearxngUrlAsync(SettingsTurn turn, SettingsAppState state, string rawUrl)
        => Decision.Check("set-searxng-url", SettingsRules.ValidateSearxngUrlRule(rawUrl)) is { } refused
            ? Task.FromResult<(SettingsAppState?, Rejected?)>((null, refused.Rejection))
            : SetVariableChoiceAsync(turn, state, SettingsControls.WebSearxngUrlVariable, rawUrl.Trim(), static (s, v) => s with { WebSearxngUrl = v });

    public async Task<SettingsAppState> SealApiKeysAsync(SettingsTurn turn, SettingsAppState state, IReadOnlyDictionary<string, string>? secretRefs)
    {
        var catalog = turn.BrainId is { Value.Length: > 0 } ? turn.OptionalNeuron<IModelCatalog>("main") : null;
        string? status = secretRefs is { Count: > 0 } && catalog is not null ? await SaveSecretRefsAsync(turn, catalog, secretRefs) : null;
        var secrets = await InspectSecretStatusesAsync(turn);
        var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
        return state with { Status = status ?? state.Status, Models = state.Models.WithCatalog(info) with { SecretStatuses = secrets, InferenceNodes = await ReadInferenceNodesAsync(turn) } };
    }

    private async Task<string?> SaveSecretRefsAsync(SettingsTurn turn, IModelCatalog catalog, IReadOnlyDictionary<string, string> secretRefs)
    {
        var saved = 0;
        string? status = null;
        foreach (var (field, secretRef) in secretRefs)
        {
            if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(secretRef)) { continue; }
            var provider = ProviderCredentialCatalog.All.FirstOrDefault(k => string.Equals(k.SecretName, field.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
            if (provider is null || (!BrainEntries.KeyedProviderIds.Contains(provider, StringComparer.Ordinal) && !BrainEntries.WebSearchKeyIds.Contains(provider, StringComparer.Ordinal))) { continue; }
            if (await TryOpenSecretRefAsync(turn, secretRef, field) is not { Length: > 0 } unsealed) { continue; }
            try { await catalog.SaveProviderCredential(provider, unsealed); saved++; }
            catch (UnauthorizedAccessException ex) { turn.Log.LogWarning(ex, "SaveProviderCredential denied for {Provider}.", provider); status = "Save your brain to store durable API keys."; }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogWarning(ex, "SaveProviderCredential failed for {Provider}.", provider); status = $"Could not save {provider} API key."; }
        }

        return status ?? (saved > 0 ? $"Saved {saved} API key(s) to Vault." : null);
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConnectInferenceNodeAsync(SettingsTurn turn, SettingsAppState state, Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (turn.BrainId is not { Value.Length: > 0 } brain)
        {
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["brain_required"], ["A signed-in brain is required to connect an inference server."])));
        }

        string Val(string k) => submitted.Values is not null && submitted.Values.TryGetValue(k, out var v) ? v?.Trim() ?? string.Empty : string.Empty;
        var url = Val("url");
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https"))
        {
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["invalid_url"], ["Enter an absolute http:// or https:// endpoint (e.g. http://dgx-spark:8000/v1)."])));
        }

        var slug = NormalizeSlug(string.IsNullOrWhiteSpace(Val("name")) ? parsed.Host : Val("name"));
        var displayTitle = string.IsNullOrWhiteSpace(Val("title")) ? slug : Val("title");
        var secretRef = submitted.SecretRefs is not null && submitted.SecretRefs.TryGetValue("token", out var sr) && !string.IsNullOrWhiteSpace(sr) ? sr.Trim() : null;
        return await ConfigureInferenceNodeAsync(turn, state, brain, slug, displayTitle, url, secretRef);
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConfigureInferenceNodeAsync(
        SettingsTurn turn, SettingsAppState state, BrainId brain, string slug, string displayTitle, string url, string? secretRef)
    {
        try
        {
            var key = DigitalBrain.Capabilities.Connections.ConnectionKeys.For(brain.Value, IInferenceConnection.ConnectorId, slug);
            if (secretRef is not null && secretBinder is not null) { await secretBinder.BindBearerEndpointAsync(brain, IInferenceConnection.ConnectorId, key, url, displayTitle, secretRef, probe: true); }
            else { await turn.Brain.Get<IInferenceConnection>(IInferenceConnection.NeuronIdOf(brain, slug)).ConfigureNode(new InferenceNodeConfig(url, displayTitle, InferenceNodeKind.RemoteCluster)); }

            var info = await TryReadModelCatalogAsync(turn, state.Models, state.Models.DefaultModel);
            var nextModels = state.Models.WithCatalog(info) with { InferenceNodes = await ReadInferenceNodesAsync(turn) };
            return (state with { Sheet = null, Models = nextModels }, new SettingsActionResult($"Connected inference node '{displayTitle}'.", NavigateSection: "models"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Connecting inference node '{Slug}' at '{Url}' failed.", slug, url);
            return (state, SettingsActionResult.Refused(new Rejected("connect-inference-node", ["probe_failed"], [$"Could not connect '{displayTitle}': {ex.Message}"])));
        }
    }

    private static string NormalizeSlug(string raw)
    {
        var slug = new string(raw.Trim().ToLowerInvariant().Select(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '-').ToArray()).Trim('-');
        return slug.Length == 0 ? "dgx-spark" : (slug.Length > 32 ? slug[..32].TrimEnd('-') : slug);
    }
}
