using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("os.settings")]
public sealed class UserSettingsNeuron(ILogger<UserSettingsNeuron> logger) : DigitalBrain.Neurons.Neuron<UserSettingsState>, IUserSettings
{
    private readonly ILogger _logger = logger;
    public Task<UserSettingsState> Read() => Task.FromResult(State);

    public async Task<UserSettingsState> Open(string section, string? item = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        var route = string.IsNullOrWhiteSpace(item) ? section.Trim() : $"{section.Trim()}:{item.Trim()}";
        await Get<IApp>(new DigitalBrain.NeuronId(Id.Brain, IntoChat.OS.Host.Primitives.AppGrainType.Name, "apps/settings"))
            .Request("navigate", route);
        return State;
    }

    public async Task<UserSettingsState> SetInference(string? model = null, float? temperature = null)
    {
        if (temperature is { } temp && (float.IsNaN(temp) || temp < 0f || temp > 2f))
        {
            throw new ArgumentOutOfRangeException(nameof(temperature), "Temperature is between 0 and 2.");
        }

        var next = State;
        var trimmedModel = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        if (trimmedModel is not null)
        {
            next = await SetProfile(State.DisplayName, State.ThemeMode, trimmedModel);
        }

        if (trimmedModel is not null || temperature is not null)
        {
            var context = Get<IAgentContext>(new DigitalBrain.NeuronId(Id.Brain, "agent-context", "context/conversation.inference"));
            var snapshot = await context.Read();
            var existing = snapshot.Entries.FirstOrDefault(entry => entry.Name == "inference");
            JsonObject inference;
            try { inference = existing is null ? new JsonObject() : JsonNode.Parse(existing.Text) as JsonObject ?? new JsonObject(); }
            catch (JsonException) { inference = new JsonObject(); }
            if (trimmedModel is not null) { inference["model"] = trimmedModel; }
            if (temperature is { } t) { inference["temperature"] = t; }
            await context.Set(new ContextEntry("inference", inference.ToJsonString(), [], [ContextTags.Inference]));
        }

        return next;
    }

    public async Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel)
    {
        var nextDefaultModel = string.IsNullOrWhiteSpace(defaultModel) ? State.DefaultModel : defaultModel.Trim();
        var nextRoles = State.Roles;
        if (!string.IsNullOrWhiteSpace(defaultModel) && nextRoles is { Length: > 0 })
        {
            var normalized = KnownModels.Find(nextDefaultModel)?.Id ?? new ModelId(nextDefaultModel);
            var list = nextRoles.ToList();
            var chatIndex = list.FindIndex(entry => entry.Role == ModelRole.Chat);
            if (chatIndex >= 0)
            {
                list[chatIndex] = new RoleChoice(ModelRole.Chat, normalized);
                nextRoles = [.. list];
            }
        }

        // ThemeMode is the one writer of light/dark; Theme is a read-compatible projection kept only so
        // brains written by older releases still deserialize. Old callers that pass "light"/"dark" as the
        // theme argument migrate into the mode.
        var nextMode = NormalizeMode(theme, State.ThemeMode);
        var next = State with
        {
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? State.DisplayName : displayName.Trim(),
            Theme = ProjectTheme(nextMode, State.Theme),
            ThemeMode = nextMode,
            DefaultModel = nextDefaultModel,
            Roles = nextRoles,
        };
        await Save(next, new UserSettingsChanged(
            next.DisplayName,
            next.Theme,
            next.DefaultModel,
            next.StylePreset,
            next.BarLayout,
            next.ThemeMode,
            next.DesktopTone,
            next.Language,
            next.TimeZone,
            next.DateFormat));
        if (!string.IsNullOrWhiteSpace(defaultModel))
        {
            await ClearStaleInferenceModelAsync();
        }
        if (!string.IsNullOrWhiteSpace(displayName) && Context.ClassOf("os.profile") is not null)
        {
            try
            {
                var profile = Brain.Get<IProfile>(new DigitalBrain.NeuronId(Id.Brain, "os.profile", "profile"));
                var currentProfile = await profile.Read();
                if (!string.Equals(currentProfile.DisplayName, next.DisplayName, StringComparison.Ordinal))
                {
                    await profile.UpdateProfile(
                        currentProfile.Handle,
                        next.DisplayName,
                        currentProfile.Bio,
                        currentProfile.PinnedApps ?? [],
                        currentProfile.AvatarUrl);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                _logger.LogDebug(
                    error,
                    "Skipping optional os.profile DisplayName sync for '{DisplayName}'.",
                    next.DisplayName);
            }
        }
        return next;
    }

    public async Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout)
    {
        var next = State with
        {
            StylePreset = string.IsNullOrWhiteSpace(stylePreset) ? State.StylePreset : SettingChoices.NormalizeStylePreset(stylePreset),
            BarLayout = string.IsNullOrWhiteSpace(barLayout) ? State.BarLayout : SettingChoices.NormalizeBarLayout(barLayout),
        };
        await Save(next, new UserSettingsChanged(
            next.DisplayName,
            next.Theme,
            next.DefaultModel,
            next.StylePreset,
            next.BarLayout,
            next.ThemeMode,
            next.DesktopTone,
            next.Language,
            next.TimeZone,
            next.DateFormat));
        return next;
    }

    public async Task<UserSettingsState> SetBarLayout(string barLayout)
    {
        var next = State with
        {
            BarLayout = string.IsNullOrWhiteSpace(barLayout) ? State.BarLayout : SettingChoices.NormalizeBarLayout(barLayout),
        };
        await Save(next, Changed(next));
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
        var normalizedArtCraftMode = string.IsNullOrWhiteSpace(artCraftDefaultMode)
            ? State.ArtCraftDefaultMode
            : artCraftDefaultMode.Trim().ToLowerInvariant() is ArtCraftEngineRunner.WasmUiMode or ArtCraftEngineRunner.McpMode
                ? artCraftDefaultMode.Trim().ToLowerInvariant()
                : State.ArtCraftDefaultMode;

        var next = State with
        {
            ThemeMode = NormalizeMode(themeMode, State.ThemeMode),
            DesktopTone = string.IsNullOrWhiteSpace(desktopTone) ? State.DesktopTone : desktopTone.Trim(),
            Language = string.IsNullOrWhiteSpace(language) ? State.Language : language.Trim(),
            TimeZone = string.IsNullOrWhiteSpace(timeZone) ? State.TimeZone : timeZone.Trim(),
            DateFormat = string.IsNullOrWhiteSpace(dateFormat) ? State.DateFormat : dateFormat.Trim(),
            ArtCraftDefaultMode = normalizedArtCraftMode,
        };
        next = next with { Theme = ProjectTheme(next.ThemeMode, next.Theme) };
        await Save(next, new UserSettingsChanged(
            next.DisplayName,
            next.Theme,
            next.DefaultModel,
            next.StylePreset,
            next.BarLayout,
            next.ThemeMode,
            next.DesktopTone,
            next.Language,
            next.TimeZone,
            next.DateFormat,
            next.ArtCraftDefaultMode));
        return next;
    }

    public async Task<UserSettingsState> SetVariable(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        var variables = State.Variables.ToList();
        var index = variables.FindIndex(entry => string.Equals(entry.Key, key, StringComparison.Ordinal));
        if (index >= 0)
        {
            variables[index] = new UserVariableEntry(key, value);
        }
        else
        {
            variables.Add(new UserVariableEntry(key, value));
        }

        var next = State with { Variables = [.. variables] };
        await Save(next, new UserSettingsChanged(
            next.DisplayName,
            next.Theme,
            next.DefaultModel,
            next.StylePreset,
            next.BarLayout,
            next.ThemeMode,
            next.DesktopTone,
            next.Language,
            next.TimeZone,
            next.DateFormat));
        return next;
    }

    public async Task<UserSettingsState> SetRole(ModelRole role, ModelId model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);

        var normalized = KnownModels.Find(model.Value)?.Id ?? new ModelId(model.Value.Trim());
        var roles = State.Roles is { Length: > 0 } existing ? existing.ToList() : new List<RoleChoice>();
        var index = roles.FindIndex(entry => entry.Role == role);
        if (index >= 0)
        {
            roles[index] = new RoleChoice(role, normalized);
        }
        else
        {
            roles.Add(new RoleChoice(role, normalized));
        }

        var next = State with
        {
            DefaultModel = role == ModelRole.Chat ? normalized.Value : State.DefaultModel,
            Roles = [.. roles],
        };
        await Save(next, new UserSettingsChanged(
            next.DisplayName,
            next.Theme,
            next.DefaultModel,
            next.StylePreset,
            next.BarLayout,
            next.ThemeMode,
            next.DesktopTone,
            next.Language,
            next.TimeZone,
            next.DateFormat,
            next.ArtCraftDefaultMode));
        if (role == ModelRole.Chat)
        {
            await ClearStaleInferenceModelAsync();
        }
        return next;
    }

    private static string NormalizeMode(string? mode, string fallback) => mode?.Trim().ToLowerInvariant() switch
    {
        "auto" => "auto",
        "light" => "light",
        "dark" => "dark",
        _ => fallback,
    };

    private static string ProjectTheme(string themeMode, string fallback) => themeMode switch
    {
        "light" => "light",
        "dark" => "dark",
        _ => string.IsNullOrWhiteSpace(fallback) ? "dark" : fallback,
    };

    private async Task ClearStaleInferenceModelAsync()
    {
        if (Context.ClassOf("agent-context") is null)
        {
            return;
        }

        try
        {
            var context = Get<IAgentContext>(new DigitalBrain.NeuronId(Id.Brain, "agent-context", "context/conversation.inference"));
            var snapshot = await context.Read();
            var existing = snapshot.Entries.FirstOrDefault(entry => entry.Name == "inference");
            if (existing is null)
            {
                return;
            }

            if (JsonNode.Parse(existing.Text) is not JsonObject inference || !inference.Remove("model"))
            {
                return;
            }

            if (inference.Count == 0)
            {
                await context.Remove("inference");
            }
            else
            {
                await context.Set(new ContextEntry("inference", inference.ToJsonString(), [], [ContextTags.Inference]));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "os.settings skipped clearing stale inference model.");
        }
    }

    private static UserSettingsChanged Changed(UserSettingsState next) => new(
        next.DisplayName,
        next.Theme,
        next.DefaultModel,
        next.StylePreset,
        next.BarLayout,
        next.ThemeMode,
        next.DesktopTone,
        next.Language,
        next.TimeZone,
        next.DateFormat,
        next.ArtCraftDefaultMode);
}
