using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Aspire.Hosting;

public static class AIHostingExtensions
{
    public const string SystemOneResourceName = "systemone";
    public const string SystemOneApiKeyLocal = "local";

    internal static readonly string EnableSensitiveDataEnvironmentKey =
        ModuleConfiguration.EnvironmentName(AIKeys.TelemetryEnableSensitiveData);

    private static AIHostingState State(IntoChatOSModuleBuilder<AIModuleHosting> module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.GetOrAddProjection(brain => new AIHostingState(brain, module.Resource));
    }

    internal static void EnsureAutoOllamaContainer(IntoChatOSBuilder brain, string endpoint)
    {
        if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode
            || !OllamaContainerOptions.Bind(brain.ApplicationBuilder.Configuration).AutoContainer
            || AIHostingState.IsHostOllamaListening(endpoint))
        {
            return;
        }

        _ = State(new IntoChatOSModuleBuilder<AIModuleHosting>(brain)).EnsureOllama();
    }

    internal static void ConfigureDeclaration(IntoChatOSBuilder brain, AIOptions options)
    {
        var module = new IntoChatOSModuleBuilder<AIModuleHosting>(brain);
        var state = State(module);
        state.EnableSensitiveData = options.Telemetry.EnableSensitiveData ?? brain.ApplicationBuilder.ExecutionContext.IsRunMode;
        state.Reasoning = options.Reasoning;
        state.AzureFoundryEndpoint = options.AzureFoundry.Endpoint;
        state.SetRoles(options.Roles);

        AddCatalogModels(state, options.Hosting.Llms, Abilities.Text, "LLM");
        AddCatalogModels(state, options.Hosting.Embeddings, Abilities.Embed, "embedding model");
        ConfigureHearAndSystemOne(module, state, options);
    }

    private static void AddCatalogModels(AIHostingState state, IEnumerable<string> names, Abilities requiredAbility, string label)
    {
        foreach (var name in names)
        {
            var card = KnownModels.Find(name) ?? throw new InvalidOperationException(
                $"'{name}' is not a catalogued {label}. Known: {string.Join(", ", KnownModels.All.Where(c => c.Can.HasFlag(requiredAbility)).Select(static c => c.Id.Value))}.");
            state.AddModel(card);
        }
    }

    private static void ConfigureHearAndSystemOne(IntoChatOSModuleBuilder<AIModuleHosting> module, AIHostingState state, AIOptions options)
    {
        var roleMap = options.Roles.ToRoleMap();
        if (TryRole(roleMap, ModelRole.Hear, out var hearId))
        {
            var card = KnownModels.Find(hearId.Value) ?? throw new InvalidOperationException(
                $"'{hearId.Value}' is not a catalogued transcription model. Known: {string.Join(", ", KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Hear)).Select(static c => c.Id.Value))}.");
            module.GetOrAddProjection(static b => new VoiceToTextHostingState(b)).SetModel(card);
        }

        if (TryRole(roleMap, ModelRole.Fast, out var fastId) && KnownModels.Find(fastId.Value) is { } fastCard && IsSystemOne(fastCard))
        {
            BindSystemOne(module, state, fastCard);
            return;
        }

        foreach (var name in options.Hosting.SystemOnes)
        {
            var card = KnownModels.Find(name) ?? throw new InvalidOperationException($"'{name}' is not a catalogued System One model.");
            if (IsSystemOne(card))
            {
                BindSystemOne(module, state, card);
            }
        }
    }

    private static void BindSystemOne(IntoChatOSModuleBuilder<AIModuleHosting> module, AIHostingState state, ModelCard card)
    {
        var systemOne = module.GetOrAddProjection(b => new SystemOneHostingState(b, module.Resource));
        systemOne.SetDefault(card, card.Provider is AiProvider.Ollama ? state.AddOllamaBackingModel(card.Id.Value) : null);
    }

    private static bool TryRole(RoleMap map, ModelRole role, out ModelId id)
        => map.Device.TryGetValue(role, out id) || map.Cloud.TryGetValue(role, out id);

    private static bool IsSystemOne(ModelCard card)
        => card.Provider == AiProvider.TypeSafe || card.Id == KnownModels.LocalJev.Id;
}
