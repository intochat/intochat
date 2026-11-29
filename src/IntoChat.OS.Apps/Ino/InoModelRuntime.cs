using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Ino.Contracts;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Ino;

public sealed record InoRuntimeView(
    ModelChoice[]? PickerChoices,
    VoiceAbilities Voice,
    string[] InstalledLocalModels,
    string? ActiveDownloadNote,
    InoResolvedModel? ResolvedModel = null);

public sealed record InoResolvedModel(string? EffectiveModel, string DisplayModel);

public sealed record InoChooseModelResult(bool Installed, string? SelectedModel, string Status, bool ClearError);

public sealed record InoSaveProviderResult(bool Saved, string? SelectedModel, string? Provider, string Status);

[Neuron("ino.model-runtime")]
internal sealed partial class InoModelRuntime : Neuron, IInoModelRuntime
{
    public const string DefaultKey = "ino/model-runtime";
    private const string ModelsKey = "main";

    [Slot(Key = "settings")] private partial IUserSettings UserSettings { get; }
    [Slot(Key = ModelsKey)] private partial IModelCatalog ModelCatalog { get; }
    [Slot(Required = false)] private partial SlotCollection<IDevice> Devices { get; }
    [Slot(Key = "ino/profile-writer")] private partial IProfileContextWriter ProfileWriter { get; }
    [Slot(Key = "compute", Required = false)] private partial ICompute? Compute { get; }

    private ILogger<InoModelRuntime>? Logger { get; }
    private MachineId? ThisMachine { get; }

    public InoModelRuntime() : this(null, null) { }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public InoModelRuntime(ILogger<InoModelRuntime>? logger = null, MachineId? thisMachine = null)
    {
        Logger = logger;
        ThisMachine = thisMachine;
    }

    public Task<UserSettingsState?> ReadSettingsAsync()
        => ReadOptionalAsync<UserSettingsState?>("settings-read", null, async () => await UserSettings.Read());

    public Task<UserSettingsState> ReadRequiredSettingsAsync() => UserSettings.Read();

    public async Task<bool> SetSmartAsync(bool on)
    {
        var updated = await UserSettings.SetVariable(InoModelSetup.SmartVariable, on ? "on" : "off");
        return InoModelSetup.IsSmart(updated);
    }

    public async Task<InoRuntimeView> ReadRuntimeViewAsync(UserSettingsState? settings = null)
    {
        var catalog = await ReadCatalogSnapshotAsync();
        var device = await ReadDeviceAsync();
        var voice = await InoModelSetup.ReadVoiceAsync(ModelCatalog, catalog?.Availability, Logger);
        var choices = catalog is { Cards.Length: > 0 }
            ? InoView.Choices(catalog.Cards, catalog.Availability, device).ToArray()
            : null;
        var localModels = InoModelSetup.InstalledLocalModels(device);
        var activeDownload = device?.Queue.FirstOrDefault(static q =>
            q.State is InstallState.Downloading or InstallState.Queued or InstallState.Verifying);
        var downloadNote = activeDownload is not null
            ? $"Preparing local model {activeDownload.Model.Value} ({activeDownload.State.ToString().ToLowerInvariant()}){(activeDownload.Percent > 0 ? $" · {(int)Math.Round(activeDownload.Percent)}%" : "")}. You can also paste a cloud API key below."
            : null;
        var resolved = settings is not null ? ResolveFromSnapshot(settings, catalog, device) : null;
        return new InoRuntimeView(choices, voice, localModels, downloadNote, resolved);
    }

    public async Task<InoResolvedModel> ResolveModelForSettingsAsync(UserSettingsState settings)
    {
        var personModel = settings.RoleOf(ModelRole.Chat)?.Value;
        if (!string.IsNullOrWhiteSpace(personModel))
        {
            return new InoResolvedModel(personModel, personModel);
        }

        var device = await ReadDeviceAsync();
        var snapshot = await ReadCatalogSnapshotAsync();
        return ResolveFromSnapshot(settings, snapshot, device);
    }

    private static InoResolvedModel ResolveFromSnapshot(UserSettingsState settings, InoCatalogSnapshot? snapshot, DeviceView? device)
    {
        var personModel = settings.RoleOf(ModelRole.Chat)?.Value;
        if (!string.IsNullOrWhiteSpace(personModel))
        {
            return new InoResolvedModel(personModel, personModel);
        }

        var preferredLocal = InoModelSetup.PreferredLocalModel(device);
        if (snapshot is not null)
        {
            if (snapshot.PickedChat is { Value.Length: > 0 } picked)
            {
                return new InoResolvedModel(picked.Value, picked.Value);
            }

            var fallbackDisplay = preferredLocal is { Length: > 0 } p ? p : KnownModels.Defaults.Device[ModelRole.Chat].Value;
            return new InoResolvedModel(null, fallbackDisplay);
        }

        var fallback = preferredLocal is { Length: > 0 } detected ? detected : KnownModels.Defaults.Device[ModelRole.Chat].Value;
        return new InoResolvedModel(fallback, fallback);
    }

    public async Task<bool> IsMissingLocalOllamaAsync()
    {
        var snapshot = await ReadCatalogSnapshotAsync();
        if (snapshot?.PickedChat is not { Value.Length: > 0 } picked) { return false; }

        var pickedCard = snapshot.Cards.FirstOrDefault(c => string.Equals(c.Id.Value, picked.Value, StringComparison.OrdinalIgnoreCase))
            ?? KnownModels.Find(picked.Value);
        if (pickedCard is not { Provider: AiProvider.Ollama }) { return false; }

        var readyIds = snapshot.Availability
            .Where(static a => a.Ready)
            .Select(static a => a.Model.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (snapshot.Cards.Any(c => c.Provider != AiProvider.Ollama && c.Can.HasFlag(Abilities.Tools) && readyIds.Contains(c.Id.Value)))
        {
            return false;
        }

        var device = await ReadDeviceAsync();
        if (device is not null)
        {
            var ollamaReachable = device.Runtimes.Any(static r => r.Id == RuntimeId.Ollama && r.Reachable);
            var hasInstalledOllama = device.Models.Any(static m =>
                m.Runtime == RuntimeId.Ollama && m.State is InstallState.Ready or InstallState.Loaded);
            return !(ollamaReachable && hasInstalledOllama);
        }

        return !readyIds.Contains(picked.Value);
    }

    public Task EnsureProfileContextAsync()
        => TryOptionalAsync("profile-context", ProfileWriter.Ensure);

    public Task<bool> IsBudgetExceededAsync()
        => Compute is { } compute
            ? ReadOptionalAsync("compute", false, async () => (await compute.Read()).BudgetExceeded)
            : Task.FromResult(false);

    public Task RecordComputeTokensAsync(long tokens)
        => Compute is { } compute
            ? TryOptionalAsync("compute-record", () => compute.Record("ino", tokens))
            : Task.CompletedTask;

    public async Task<string> ApplyLocalModelAsync(string? requestedModel)
    {
        var device = await ReadDeviceAsync();
        var preferred = InoModelSetup.PreferredLocalModel(device);
        var model = !string.IsNullOrWhiteSpace(requestedModel)
            ? requestedModel.Trim()
            : preferred ?? KnownModels.Defaults.Device[ModelRole.Chat].Value;
        var modelId = KnownModels.Find(model)?.Id ?? new ModelId(model);
        await SetChatRoleAsync(modelId);
        return modelId.Value;
    }

    public async Task<InoChooseModelResult> ChooseModelAsync(string model, bool makeDefault, string? statusOverride = null)
    {
        InoCallers.RequireInoScreen(Context.Caller, Id.Brain, "Choosing the model");
        var trimmed = model.Trim();
        var card = KnownModels.Find(trimmed);
        var modelId = card?.Id ?? new ModelId(trimmed);
        var label = card?.Name ?? modelId.Value;

        var deviceNeuron = GetThisDevice();
        if (deviceNeuron is not null && card is not { Where: not Where.Device })
        {
            var catalog = await ReadCatalogSnapshotAsync();
            var deviceView = await ReadDeviceAsync();
            var deviceModel = deviceView?.Models.FirstOrDefault(m => string.Equals(m.Card.Id.Value, modelId.Value, StringComparison.OrdinalIgnoreCase));
            var alreadyReady = deviceModel is { State: InstallState.Ready or InstallState.Loaded }
                || (deviceModel is null && catalog?.Availability.FirstOrDefault(a => string.Equals(a.Model.Value, modelId.Value, StringComparison.OrdinalIgnoreCase)) is { Ready: true })
                || (deviceModel is null && card is null);

            if (!alreadyReady)
            {
                if (deviceModel is { Fit: Fit.WontFit })
                {
                    return new InoChooseModelResult(Installed: true, SelectedModel: null, Status: $"{label} is too big for this device.", ClearError: false);
                }

                if (makeDefault)
                {
                    await deviceNeuron.Use(ModelRole.Chat, modelId);
                }
                else
                {
                    await deviceNeuron.Install(modelId);
                }

                return new InoChooseModelResult(Installed: true, SelectedModel: null, Status: $"Installing {label}…", ClearError: true);
            }
        }

        if (makeDefault)
        {
            await SetChatRoleAsync(modelId);
        }

        var status = statusOverride ?? (makeDefault ? $"Default Chat model set to {label}" : $"Switched conversation to {label}");
        return new InoChooseModelResult(Installed: false, SelectedModel: modelId.Value, Status: status, ClearError: false);
    }

    public async Task<InoSaveProviderResult> SaveProviderCredentialAsync(string? rawProvider, string credential)
    {
        InoCallers.RequireInoScreen(Context.Caller, Id.Brain, "Saving a provider credential");
        var provider = !string.IsNullOrWhiteSpace(rawProvider)
            ? rawProvider.Trim().ToLowerInvariant()
            : InoModelSetup.InferProviderFromCredential(credential);
        try
        {
            await ModelCatalog.SaveProviderCredential(provider, credential);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogProviderSaveFailed(log, error, provider); }
            return new InoSaveProviderResult(Saved: false, SelectedModel: null, Provider: provider, Status: InoModel.Failed);
        }

        var defaultModel = InoModelSetup.DefaultModelForProvider(provider);
        await SetChatRoleAsync(defaultModel);
        return new InoSaveProviderResult(
            Saved: true,
            SelectedModel: defaultModel.Value,
            Provider: provider,
            Status: $"Saved {provider} credential · Ready on {defaultModel.Value}");
    }

    private async Task SetChatRoleAsync(ModelId model)
    {
        var persisted = false;
        await TryOptionalAsync("model-catalog-set-role", async () =>
        {
            await ModelCatalog.SetRole(ModelRole.Chat, model);
            persisted = true;
        });
        if (!persisted)
        {
            await TryOptionalAsync("settings-set-role", () => UserSettings.SetRole(ModelRole.Chat, model));
        }
    }

    private Task<InoCatalogSnapshot?> ReadCatalogSnapshotAsync()
        => ReadOptionalAsync<InoCatalogSnapshot?>("model-catalog", null, async () =>
        {
            var cards = await ModelCatalog.List(Abilities.Text);
            var availability = await ModelCatalog.Availability();
            ModelId? picked = null;
            try
            {
                var chosen = await ModelCatalog.Pick(ModelRole.Chat);
                if (!string.IsNullOrWhiteSpace(chosen.Value))
                {
                    picked = chosen;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, "model-catalog-pick"); }
            }

            return new InoCatalogSnapshot(picked, cards, availability);
        });

    private Task<DeviceView?> ReadDeviceAsync()
        => ReadOptionalAsync<DeviceView?>("device-read", null, async () =>
        {
            var device = GetThisDevice();
            return device is null ? null : await device.Read();
        });

    private IDevice? GetThisDevice()
        => ThisMachine is { Value.Length: > 0 } machine && Id.Brain.Value is { Length: > 0 }
            ? Devices[new NeuronId(Id.Brain, "devices.device", $"devices/{machine.Value}")]
            : null;

    private async Task TryOptionalAsync(string target, Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
        }
    }

    private async Task<T> ReadOptionalAsync<T>(string target, T fallback, Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (Logger is { } log) { InoLog.LogOptionalUnavailable(log, error, target); }
            return fallback;
        }
    }
}
