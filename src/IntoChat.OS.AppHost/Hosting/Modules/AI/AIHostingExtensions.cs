using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Aspire.Hosting;

public static class AIHostingExtensions
{
    public const string SystemOneResourceName = "systemone";
    // The adapter checks no key; the integration still needs one to be Ready.
    public const string SystemOneApiKeyLocal = "local";

    internal static readonly string EnableSensitiveDataEnvironmentKey =
        ModuleConfiguration.EnvironmentName(AIKeys.TelemetryEnableSensitiveData);

    // The declaration API is the typed AIOptions extension family (WithModel, WithRole, WithoutRole,
    // WithoutLocalModels): carried by configuration and resolved once at bind in ConfigureDeclaration.
    private static AIHostingState State(IntoChatOSModuleBuilder<AIModuleHosting> module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.GetOrAddProjection(brain => new AIHostingState(brain, module.Resource));
    }

    internal static void EnsureAutoOllamaContainer(IntoChatOSBuilder brain, string endpoint)
    {
        if (brain.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return;
        }
        if (!OllamaContainerOptions.Bind(brain.ApplicationBuilder.Configuration).AutoContainer)
        {
            return;
        }
        if (AIHostingState.IsHostOllamaListening(endpoint))
        {
            return;
        }

        var module = new IntoChatOSModuleBuilder<AIModuleHosting>(brain);
        _ = State(module).EnsureOllama();
    }

    internal static void ConfigureDeclaration(IntoChatOSBuilder brain, AIOptions options)
    {
        var module = new IntoChatOSModuleBuilder<AIModuleHosting>(brain);
        var state = State(module);
        state.EnableSensitiveData = options.Telemetry.EnableSensitiveData ?? false;
        state.Reasoning = options.Reasoning;
        state.AzureFoundryEndpoint = options.AzureFoundry.Endpoint;
        state.SetRoles(options.Roles);

        foreach (var name in options.Hosting.Llms)
        {
            var card = KnownModels.Find(name) ?? throw new InvalidOperationException(
                $"'{name}' is not a catalogued LLM. Known: {string.Join(", ", KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Text)).Select(static c => c.Id.Value))}.");
            state.AddModel(card);
        }

        foreach (var name in options.Hosting.Embeddings)
        {
            var card = KnownModels.Find(name) ?? throw new InvalidOperationException(
                $"'{name}' is not a catalogued embedding model. Known: {string.Join(", ", KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Embed)).Select(static c => c.Id.Value))}.");
            state.AddModel(card);
        }

        var roleMap = options.Roles.ToRoleMap();
        if (TryRole(roleMap, ModelRole.Hear, out var hearId))
        {
            var card = KnownModels.Find(hearId.Value) ?? throw new InvalidOperationException(
                $"'{hearId.Value}' is not a catalogued transcription model. Known: {string.Join(", ", KnownModels.All.Where(static c => c.Can.HasFlag(Abilities.Hear)).Select(static c => c.Id.Value))}.");
            var voice = module.GetOrAddProjection(static b => new VoiceToTextHostingState(b));
            voice.SetModel(card);
        }

        if (TryRole(roleMap, ModelRole.Fast, out var fastId) && KnownModels.Find(fastId.Value) is { } fastCard && IsSystemOne(fastCard))
        {
            var systemOne = module.GetOrAddProjection(b => new SystemOneHostingState(b, module.Resource));
            if (fastCard.Provider is AiProvider.Ollama) { systemOne.SetDefault(fastCard, state.AddOllamaBackingModel(fastCard.Id.Value)); }
            else { systemOne.SetDefault(fastCard, null); }
        }
        else
        {
            foreach (var name in options.Hosting.SystemOnes)
            {
                var card = KnownModels.Find(name) ?? throw new InvalidOperationException(
                    $"'{name}' is not a catalogued System One model.");
                if (!IsSystemOne(card)) { continue; }
                var systemOne = module.GetOrAddProjection(b => new SystemOneHostingState(b, module.Resource));
                if (card.Provider is AiProvider.Ollama) { systemOne.SetDefault(card, state.AddOllamaBackingModel(card.Id.Value)); }
                else { systemOne.SetDefault(card, null); }
            }
        }
    }

    private static bool TryRole(RoleMap map, ModelRole role, out ModelId id)
        => map.Device.TryGetValue(role, out id) || map.Cloud.TryGetValue(role, out id);

    private static bool IsSystemOne(ModelCard card)
        => card.Provider == AiProvider.TypeSafe || card.Id == KnownModels.LocalJev.Id;
}
