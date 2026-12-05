/*
# ModelsBillingSettings
Sub-screen for model role selection, AI provider credentials, and compute budget controls under System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Contracts;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.UI.Controls;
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
    IReadOnlyList<UserVariableEntry>? Variables = null)
{
    public ModelsBillingSettingsState()
        : this(
            AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    // An unset model stays empty so catalog/role resolution picks the active cloud or device default cleanly.
    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [Invariant("Monthly compute budget cap is positive and within platform bounds."), JsonIgnore]
    public Rule ValidBudgetCapInvariant => SettingsRules.ValidateBudget(MonthlyBudgetMicros);

    public Decision<ModelsBillingSettingsState> ApplyBudgetCap([Sample(50_000_000L, 0L)] long monthlyBudgetMicros)
    {
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(monthlyBudgetMicros)) is { } rejected)
        {
            return rejected;
        }

        return Decision.Accept(this with
        {
            Section = "billing",
            MonthlyBudgetMicros = monthlyBudgetMicros,
            ComputeBudgetUsd = SettingsRules.FormatUsd(monthlyBudgetMicros),
        });
    }
}

/// <summary>
/// Bounded-context Settings sub-screen for AI Models, Providers, Role Assignments,
/// Local Installs, Web Search, API Keys Vault, and Compute Billing.
/// </summary>
[Neuron("settings.models")]
// The owner sets what this PC lends the brain from here too (Run code on this PC): the device link admits only the owner present,
// so this screen is an owner surface and calls the link itself, as the devices screen does.
[DigitalBrain.Access.OwnerSurface]
public sealed class ModelsBillingSettings : AggregateScreen<ModelsBillingSettingsState>
{
    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    private IModelCatalog? ModelCatalog => OptionalNeuron<IModelCatalog>("main");
    private ICompute? Compute => OptionalNeuron<ICompute>("compute");
    private IntoChat.OS.Modules.Devices.Link.IDeviceLink? DeviceLink => OptionalNeuron<IntoChat.OS.Modules.Devices.Link.IDeviceLink>("device-link");

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private MachineId? ThisMachine { get; }
    public ISecretVaultPort? SecretVaultPort { get; }
    private IBrainProviderKeyStatus? KeyStatus { get; }
    public IOptions<WebModuleOptions>? WebOptions { get; }
    private IClientCodeSandboxConsent? ClientComputeConsent { get; }

    public ModelsBillingSettings() : this(null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public ModelsBillingSettings(
        MachineId? thisMachine = null,
        ISecretVaultPort? secretVaultPort = null,
        IBrainProviderKeyStatus? keyStatus = null,
        IOptions<WebModuleOptions>? webOptions = null,
        IClientCodeSandboxConsent? clientComputeConsent = null)
    {
        ThisMachine = thisMachine;
        SecretVaultPort = secretVaultPort;
        KeyStatus = keyStatus;
        WebOptions = webOptions;
        ClientComputeConsent = clientComputeConsent;
    }

    protected override string Title => State.Section switch
    {
        "billing" => "Billing & Usage",
        "keys" => "API keys",
        _ => "AI",
    };

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        foreach (var role in Enum.GetValues<ModelRole>()) { await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.RoleKey(role)); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.WebSearchProvider);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ReasoningEffort);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.VoicePersona);
        await FollowChild<IFormControl, Submitted>(SettingsControls.InstallModel);
        await FollowChild<IFormControl, Submitted>(SettingsControls.SearxngUrl);
        await FollowChild<IFormControl, Submitted>(SettingsControls.ApiKeys);
        foreach (var provider in ProviderCredentialCatalog.All)
        {
            await FollowChild<IFormControl, Submitted>(SettingsControls.ProviderKeyFormKey(provider.Id));
        }
        if (ThisMachine is { Value.Length: > 0 } machine)
        {
            try { await Follow<IDevice, InstallChanged>($"devices/{machine.Value}"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDevice InstallChanged follow."); }
        }
    }

    public Task<ModelsBillingSettingsState> ReadState() => Task.FromResult(State);

    public async Task<SettingsActionResult> Sync(string section, string? subPage, bool resolveAutomaticModel = false)
    {
        var next = State with { Section = section, SubPage = subPage };
        var user = await TryReadUserSettingsAsync();
        // The catalog's automatic model only stands in when the person never chose a default model of their own.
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

        if (section == "billing")
        {
            next = await ReadComputeSummaryAsync(next);
        }
        else if (section == "keys")
        {
            next = next with { SecretStatuses = await InspectSecretStatusesAsync() };
        }
        else
        {
            var info = await TryReadModelCatalogAsync(next.DefaultModel);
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
                var (webProvider, searxngUrl) = ResolveWebSearchSettings(next.Variables ?? []);
                next = next with
                {
                    SecretStatuses = await InspectSecretStatusesAsync(),
                    WebSearchProvider = webProvider,
                    WebSearxngUrl = searxngUrl,
                };
            }
        }

        await Show(next);
        return new SettingsActionResult($"Settings · {section}");
    }

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.Section, sync.SubPage, sync.ResolveAutomaticModel);
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));
    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));
    [On] public Task OnSetBudget(SettingsSetBudget req) => Report(SetBudget(req));
    [On] public Task OnSetDeviceConsent(SettingsSetDeviceConsent req) => Report(SetClientCodeSandboxAsync(req));

    // Settings hears every action's outcome: it shows the status, or the rejection banner and the Rejected an operation caller reads.
    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

    public async Task<SettingsActionResult> SetBudget(SettingsSetBudget request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var decision = State.ApplyBudgetCap(request.MonthlyBudgetMicros);
        if (decision.IsRefused)
        {
            return SettingsActionResult.Refused(decision.Rejection!);
        }

        var next = decision.Next!;
        // A cap the compute neuron refused is no cap: its failure reaches the set-budget caller.
        if (Compute is { } compute)
        {
            await compute.SetBudget(request.MonthlyBudgetMicros);
            next = await ReadComputeSummaryAsync(next);
        }

        await Show(next);
        return new SettingsActionResult($"Updated monthly compute cap to {next.ComputeBudgetUsd}.", NavigateSection: "billing");
    }

    // Run code on this PC, as the owner's own press (the switch's command to this screen, so their call): the device link decides
    // first; only a change it accepted is kept in the consent store and the variable. A refusal is Settings' rejection banner, and the
    // switch draws the value it had.
    private async Task<SettingsActionResult> SetClientCodeSandboxAsync(SettingsSetDeviceConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!string.Equals(request.Key, SettingsControls.AllowClientCodeSandbox, StringComparison.Ordinal) || State.AllowClientCodeSandbox == request.IsOn
            || SettingsRules.IsManaged(State.Variables, request.Key))
        {
            return new SettingsActionResult("Settings · models");
        }

        if (DeviceLink is { } link)
        {
            try { await link.SetAllowClientCodeSandbox(request.IsOn); }
            catch (UnauthorizedAccessException refused)
            {
                Log.LogWarning(refused, "The device link refused a change from Settings.");
                return SettingsActionResult.Refused(DevicesSettings.ConsentRefusal);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceLink call in minimal host."); }
        }

        try { await UserSettings.SetVariable(ClientComputeConsentPolicy.SettingsVariableKey, request.IsOn ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping compute toggle persistence."); }

        ClientComputeConsent?.Set(request.IsOn);
        await Show(State with { AllowClientCodeSandbox = request.IsOn });
        return new SettingsActionResult("Settings · models");
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var key = SignalChild;
        if (SettingsControls.RoleOf(key) is { } role) { return SetRoleAsync(role, changed.Id); }
        return key switch
        {
            SettingsControls.WebSearchProvider => SetVariableChoiceAsync(SettingsControls.WebSearchProviderVariable, SettingsControls.TryNormalizeSearchProvider(changed.Id), (s, v) => s with { WebSearchProvider = v }),
            SettingsControls.ReasoningEffort => SetVariableChoiceAsync(SettingsControls.ReasoningEffortVariable, SettingsControls.TryNormalizeReasoningEffort(changed.Id), (s, v) => s with { ReasoningEffort = v }),
            SettingsControls.VoicePersona => SetVariableChoiceAsync(SettingsControls.VoicePersonaVariable, SettingsControls.TryNormalizeVoicePersona(changed.Id), (s, v) => s with { VoicePersona = v }),
            _ => Task.CompletedTask,
        };
    }

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        string? Val(string f) => submitted.Values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        return SignalChild switch
        {
            SettingsControls.InstallModel => InstallModelAsync(Val("model")),
            SettingsControls.SearxngUrl => SetSearxngUrlAsync(Val("url") ?? ""),
            SettingsControls.ApiKeys => SealApiKeysAsync(submitted.SecretRefs),
            var key when SettingsControls.IsProviderKeyFormKey(key) => SealApiKeysAsync(submitted.SecretRefs),
            _ => Task.CompletedTask,
        };
    }

    [On]
    public async Task OnInstallChanged(InstallChanged? changed)
    {
        if (changed is null) { return; }
        var info = await TryReadModelCatalogAsync(State.DefaultModel);
        await Show(State with
        {
            Roles = info.Roles.Length > 0 ? info.Roles : State.Roles,
            Providers = info.Providers.Length > 0 ? info.Providers : State.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device ?? State.Device,
        });
    }

    protected override Node Render(ModelsBillingSettingsState state) => state.Section switch
    {
        "billing" => SettingsWorkspaceAndSystemView.RenderBillingSection(state),
        "keys" => SettingsConnectionsAndKeysView.RenderKeysSection(state, ChildBuilders),
        _ => SettingsModelsAndWebView.RenderModelsSection(state, state.SubPage, ChildBuilders),
    };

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
            var reason = lastError?.Message is { Length: > 0 } msg ? msg : "Could not save model role selection.";
            await Publish(SettingsActionResult.Refused(new Rejected("set-role", ["persistence-failed"], [reason])).ToOutcome());
            return;
        }

        var nextDefault = role == ModelRole.Chat ? trimmed : State.DefaultModel;
        var info = await TryReadModelCatalogAsync(nextDefault);
        var baseRoles = info.Roles.Length > 0 ? info.Roles : (State.Roles is { Length: > 0 } r ? r : SettingsProviderProjection.DefaultRoles(State));
        await Show(State with
        {
            DefaultModel = nextDefault,
            Roles = baseRoles.Select(row => row.Role == role ? row with { Selected = trimmed } : row).ToArray(),
            Providers = info.Providers.Length > 0 ? info.Providers : State.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device ?? State.Device,
        });
    }

    private async Task InstallModelAsync(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) { return; }
        var modelId = KnownModels.Find(model.Trim())?.Id ?? new ModelId(model.Trim());
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain || ThisMachine is not { Value.Length: > 0 } machine) { return; }

        try
        {
            var device = Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}"));
            await device.Install(modelId);
            var snapshot = await device.Read();
            var info = await TryReadModelCatalogAsync(State.DefaultModel);
            await Show(State with
            {
                Roles = info.Roles.Length > 0 ? info.Roles : State.Roles,
                Providers = info.Providers.Length > 0 ? info.Providers : State.Providers,
                LocalOllamaEndpoint = info.LocalEndpoint,
                Device = snapshot,
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IDevice.Install failed."); }
    }

    private async Task SetVariableChoiceAsync(string varKey, string? normalized, Func<ModelsBillingSettingsState, string, ModelsBillingSettingsState> apply)
    {
        if (normalized is null) { return; }
        IReadOnlyList<UserVariableEntry> vars = State.Variables ?? [];
        try { vars = (await UserSettings.SetVariable(varKey, normalized)).Variables ?? vars; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Skipping {Key} persistence.", varKey);
            vars = SettingsRules.UpsertVariableEntry(vars, varKey, normalized);
        }
        await Show(apply(State with { Variables = [.. vars.Where(static v => !string.IsNullOrWhiteSpace(v.Key))] }, normalized));
    }

    private async Task SetSearxngUrlAsync(string rawUrl)
    {
        if (Decision.Check("set-searxng-url", SettingsRules.ValidateSearxngUrlRule(rawUrl)) is { } refused)
        {
            await Publish(SettingsActionResult.Refused(refused.Rejection).ToOutcome());
            return;
        }
        await SetVariableChoiceAsync(SettingsControls.WebSearxngUrlVariable, rawUrl.Trim(), (s, v) => s with { WebSearxngUrl = v });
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
        var info = await TryReadModelCatalogAsync(State.DefaultModel);
        await Show(State with
        {
            SecretStatuses = secrets,
            Roles = info.Roles.Length > 0 ? info.Roles : State.Roles,
            Providers = info.Providers.Length > 0 ? info.Providers : State.Providers,
            LocalOllamaEndpoint = info.LocalEndpoint,
            Device = info.Device ?? State.Device,
        });
    }

    private async Task<(SettingsRoleRow[] Roles, SettingsProviderRow[] Providers, string? AutomaticModel, string LocalEndpoint, DeviceView? Device)> TryReadModelCatalogAsync(string? personModel)
    {
        if (TryBrainOrNull() is not { Value.Length: > 0 } brain)
        {
            return (State.Roles ?? [], State.Providers ?? [], null, State.LocalOllamaEndpoint, State.Device);
        }

        DeviceView? deviceView = null;
        if (ThisMachine is { Value.Length: > 0 } machine)
        {
            try { deviceView = await Brain.Get<IDevice>(new NeuronId(brain, "devices.device", $"devices/{machine.Value}")).Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IDevice.Read failed."); }
        }

        var ollamaEndpoint = deviceView?.Runtimes.FirstOrDefault(static r => r.Id == RuntimeId.Ollama)?.Endpoint?.ToString();
        var endpoint = !string.IsNullOrWhiteSpace(ollamaEndpoint) ? ollamaEndpoint : (string.IsNullOrWhiteSpace(State.LocalOllamaEndpoint) ? IntoChatOSNames.LocalOllamaEndpoint : State.LocalOllamaEndpoint);

        try
        {
            if (ModelCatalog is not { } catalog)
            {
                var fb = deviceView is not null ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint) : State.Providers ?? [];
                return (State.Roles ?? [], fb, null, endpoint, deviceView);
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

            return (SettingsProviderProjection.BuildRoleRows(cards, avail, roleMap, personModel), SettingsProviderProjection.BuildProviderRows(cards, avail, deviceView, endpoint), autoModel, endpoint, deviceView);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IModelCatalog optional.");
            var fb = deviceView is not null ? SettingsProviderProjection.BuildProviderRows([], new Dictionary<string, ModelAvailability>(StringComparer.OrdinalIgnoreCase), deviceView, endpoint) : State.Providers ?? [];
            return (State.Roles ?? [], fb, null, endpoint, deviceView);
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

    // The API keys the page lists, by the Identity provider id each one is sealed under (provider:{id}).
    private static readonly (string Key, string Provider)[] ProviderKeys =
    [
        ("ANTHROPIC_API_KEY", "anthropic"), ("OPENAI_API_KEY", "openai"), ("GOOGLE_API_KEY", "google"),
        ("OPENROUTER_API_KEY", "openrouter"), ("XAI_API_KEY", "xai"), ("BRAVE_API_KEY", "brave"), ("TAVILY_API_KEY", "tavily"),
    ];

    // Key status comes from Identity, the store SaveProviderCredential seals into; it carries provider ids only.
    private async Task<IReadOnlyDictionary<string, bool>> InspectSecretStatusesAsync()
    {
        string[] configured = [];
        if (KeyStatus is { } status && TryBrainOrNull() is { Value.Length: > 0 } brain)
        {
            try { configured = await status.Configured(brain.Value); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IBrainProviderKeyStatus optional."); }
        }
        return ProviderKeys.ToDictionary(static k => k.Key, k => configured.Contains(k.Provider, StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<string?> TryOpenSecretRefAsync(string secretRef, string field)
    {
        var trimmed = secretRef.Trim();
        if (SecretVaultPort is { } port)
        {
            try
            {
                var r = await port.Resolve(new SecretRef { Reference = trimmed, Label = field, Status = SecretStatus.Set }, CancellationToken.None);
                if (r.Status == SecretVaultStatus.Ok && !string.IsNullOrWhiteSpace(r.Value)) { return r.Value.Trim(); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ISecretVaultPort.Resolve failed."); }
        }
        return null;
    }

    private (string? Provider, string? SearxngUrl) ResolveWebSearchSettings(IReadOnlyList<UserVariableEntry> variables)
    {
        var configured = WebOptions?.Value;
        var provider = configured?.Provider.ToString() ?? State.WebSearchProvider;
        var searxngUrl = configured?.SearxngUrl?.ToString() ?? State.WebSearxngUrl;
        foreach (var entry in variables)
        {
            if (entry.Key == SettingsControls.WebSearchProviderVariable && SettingsControls.TryNormalizeSearchProvider(entry.Value) is { } p) { provider = p; }
            else if (entry.Key == SettingsControls.WebSearxngUrlVariable && !string.IsNullOrWhiteSpace(entry.Value)) { searxngUrl = entry.Value.Trim(); }
        }
        return (provider, searxngUrl);
    }

    private async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
    }

    private BrainId? TryBrainOrNull()
        => ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in ModelsBillingSettings."));
}
