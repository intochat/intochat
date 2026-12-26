using IntoChat.Sdk.Settings;
using System.Text.Json.Nodes;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI.Agents.Context;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using ModelRole = IntoChat.Sdk.AI.Models.ModelRole;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.System;


[GrainType("os.settings"), OwnerSurface]
internal sealed partial class UserSettingsNeuron(
    [PersistentState("os-settings", "brain-state")] IPersistentState<UserSettingsState> state,
    ILogger<UserSettingsNeuron> logger) : Neuron<UserSettingsState>(state), IUserSettings
{
    public Task<UserSettingsState> Read() => Task.FromResult(State);

    public async Task<UserSettingsState> Open(string section, string? item = null)
    {
        this.RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        var route = string.IsNullOrWhiteSpace(item) ? section.Trim() : $"{section.Trim()}:{item.Trim()}";
        await Emit(new IntoChat.Sdk.Sandbox.Software.SettingsNavigationRequested(route));
        return State;
    }

    public async Task<UserSettingsState> SetInference(string? model = null, float? temperature = null)
    {
        this.RequireSameBrain();
        if (temperature is { } temp && (float.IsNaN(temp) || temp < 0f || temp > 2f))
        {
            throw new ArgumentOutOfRangeException(nameof(temperature), "Temperature is between 0 and 2.");
        }

        var next = State;
        var trimmedModel = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (trimmedModel is not null) { next = await SetProfile(State.DisplayName, State.ThemeMode, trimmedModel); }
        if (trimmedModel is not null || temperature is not null) { await WriteInferenceContextAsync(trimmedModel, temperature); }
        return next;
    }

    public async Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel)
    {
        this.RequireSameBrain();
        var nextDefaultModel = string.IsNullOrWhiteSpace(defaultModel) ? State.DefaultModel : defaultModel.Trim();
        var nextMode = UserSettingsPatchApplier.NormalizeMode(theme, State.ThemeMode);
        var next = State with
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? State.DisplayName : displayName.Trim(),
            Theme = UserSettingsPatchApplier.ProjectTheme(nextMode, State.Theme),
            ThemeMode = nextMode,
            DefaultModel = nextDefaultModel,
            Roles = UserSettingsPatchApplier.UpdateChatRole(State.Roles, defaultModel, nextDefaultModel),
        };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        if (!string.IsNullOrWhiteSpace(defaultModel)) { await ClearStaleInferenceModelAsync(); }
        if (!string.IsNullOrWhiteSpace(displayName)) { await SyncProfileDisplayNameAsync(next.DisplayName); }
        return next;
    }

    public async Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout)
    {
        this.RequireSameBrain();
        var next = State with
        {
            StylePreset = string.IsNullOrWhiteSpace(stylePreset) ? State.StylePreset : SettingChoices.NormalizeStylePreset(stylePreset),
            BarLayout = string.IsNullOrWhiteSpace(barLayout) ? State.BarLayout : SettingChoices.NormalizeBarLayout(barLayout),
        };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        return next;
    }

    public async Task<UserSettingsState> SetBarLayout(string barLayout)
    {
        this.RequireSameBrain();
        var next = State with { BarLayout = string.IsNullOrWhiteSpace(barLayout) ? State.BarLayout : SettingChoices.NormalizeBarLayout(barLayout) };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        return next;
    }

    public async Task<UserSettingsState> SetPreferences(
        string? themeMode = null,
        string? desktopTone = null,
        string? language = null,
        string? timeZone = null,
        string? dateFormat = null,
        string? artCraftDefaultMode = null)
    {
        this.RequireSameBrain();
        var nextMode = UserSettingsPatchApplier.NormalizeMode(themeMode, State.ThemeMode);
        var next = State with
        {
            Theme = UserSettingsPatchApplier.ProjectTheme(nextMode, State.Theme),
            ThemeMode = nextMode,
            DesktopTone = string.IsNullOrWhiteSpace(desktopTone) ? State.DesktopTone : desktopTone.Trim(),
            Language = string.IsNullOrWhiteSpace(language) ? State.Language : language.Trim(),
            TimeZone = string.IsNullOrWhiteSpace(timeZone) ? State.TimeZone : timeZone.Trim(),
            DateFormat = string.IsNullOrWhiteSpace(dateFormat) ? State.DateFormat : dateFormat.Trim(),
            ArtCraftDefaultMode = UserSettingsPatchApplier.NormalizeArtCraftMode(artCraftDefaultMode, State.ArtCraftDefaultMode),
        };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        return next;
    }

    public async Task<UserSettingsState> SetVariable(string key, string value)
    {
        this.RequireSameBrain();
        var allowedKey = UserSettingsKeyPolicy.EnsureAllowed(key);
        ArgumentNullException.ThrowIfNull(value);

        var variables = (State.Variables ?? []).ToList();
        var index = variables.FindIndex(entry => string.Equals(entry.Key, allowedKey, StringComparison.Ordinal));
        if (index >= 0) { variables[index] = new UserVariableEntry(allowedKey, value); }
        else { variables.Add(new UserVariableEntry(allowedKey, value)); }

        var next = State with { Variables = [.. variables] };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        return next;
    }

    public async Task<UserSettingsState> SetRole(ModelRole role, ModelId model)
    {
        this.RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var normalized = KnownModels.Find(model.Value)?.Id ?? new ModelId(model.Value.Trim());
        var roles = State.Roles is { Length: > 0 } existing ? existing.ToList() : new List<RoleChoice>();
        var index = roles.FindIndex(entry => entry.Role == role);
        if (index >= 0) { roles[index] = new RoleChoice(role, normalized); }
        else { roles.Add(new RoleChoice(role, normalized)); }

        var next = State with { DefaultModel = role == ModelRole.Chat ? normalized.Value : State.DefaultModel, Roles = [.. roles] };
        await Save(next, UserSettingsPatchApplier.Changed(next));
        if (role == ModelRole.Chat) { await ClearStaleInferenceModelAsync(); }
        return next;
    }

    public async Task<UserSettingsState> Patch(PreferencesPatch patch)
    {
        this.RequireSameBrain();
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.IsEmpty) { return State; }

        var next = UserSettingsPatchApplier.ApplyPatch(State, patch);
        await Save(next, UserSettingsPatchApplier.Changed(next));
        if (!string.IsNullOrWhiteSpace(patch.DefaultModel)) { await ClearStaleInferenceModelAsync(); }
        if (!string.IsNullOrWhiteSpace(patch.DisplayName)) { await SyncProfileDisplayNameAsync(next.DisplayName); }
        return next;
    }

    private T ResolveContract<T>(NeuronId id) where T : class
        => ContractGrainBridge.TryResolve(Services, typeof(T), id, out var resolved) && resolved is T typed
            ? typed
            : Services.GetRequiredService<INeuronProxies>().Get<T>(id);

    private async Task WriteInferenceContextAsync(string? trimmedModel, float? temperature)
    {
        var context = ResolveContract<IAgentContext>(new NeuronId(Id.Brain, "agent-context", "context/conversation.inference"));
        var snapshot = await context.Read();
        var existing = snapshot.Entries.FirstOrDefault(entry => entry.Name == "inference");
        JsonObject inference;
        try { inference = existing is null ? new JsonObject() : JsonNode.Parse(existing.Text) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { inference = new JsonObject(); }
        if (trimmedModel is not null) { inference["model"] = trimmedModel; }
        if (temperature is { } t) { inference["temperature"] = t; }
        await context.Set(new ContextEntry("inference", inference.ToJsonString(), [], [ContextTags.Inference]));
    }

    private async Task SyncProfileDisplayNameAsync(string displayName)
    {
        if (!this.HasContract("os.profile")) { return; }
        try
        {
            var profile = ResolveContract<IProfile>(new NeuronId(Id.Brain, "os.profile", "profile"));
            var currentProfile = await profile.Read();
            if (!string.Equals(currentProfile.DisplayName, displayName, StringComparison.Ordinal))
            {
                await profile.UpdateProfile(currentProfile.Handle, displayName, currentProfile.Bio, currentProfile.PinnedApps ?? [], currentProfile.AvatarUrl);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            LogProfileSyncSkipped(logger, error, displayName);
        }
    }

    private async Task ClearStaleInferenceModelAsync()
    {
        if (!this.HasContract("agent-context")) { return; }
        try
        {
            var context = ResolveContract<IAgentContext>(new NeuronId(Id.Brain, "agent-context", "context/conversation.inference"));
            var snapshot = await context.Read();
            var existing = snapshot.Entries.FirstOrDefault(entry => entry.Name == "inference");
            if (existing is null || JsonNode.Parse(existing.Text) is not JsonObject inference || !inference.Remove("model")) { return; }
            if (inference.Count == 0) { await context.Remove("inference"); }
            else { await context.Set(new ContextEntry("inference", inference.ToJsonString(), [], [ContextTags.Inference])); }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogStaleInferenceSkipped(logger, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping optional os.profile DisplayName sync for '{DisplayName}'.")]
    private static partial void LogProfileSyncSkipped(ILogger logger, Exception error, string displayName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "os.settings skipped clearing stale inference model.")]
    private static partial void LogStaleInferenceSkipped(ILogger logger, Exception error);
}