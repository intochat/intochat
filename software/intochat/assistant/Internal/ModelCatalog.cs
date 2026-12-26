using ModelRole = IntoChat.Sdk.AI.ModelRole;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal;

[GenerateSerializer, Alias("assistant.model-catalog-state")]
internal sealed class ModelCatalogState
{
    [Id(0)] public List<ModelCard> Models { get; set; } = [];
    [Id(1)] public Dictionary<ModelRole, string> RoleDefaults { get; set; } = [];
}

[GrainType(IAiModels.TypeName)]
internal sealed class ModelCatalog(
    [PersistentState("model-catalog", "brain-state")] IPersistentState<ModelCatalogState> state,
    TimeProvider clock)
    : Neuron<ModelCatalogState>(state), IAiModels
{
    public Task<ModelCatalogSnapshot> ListAsync(ModelRole? role = null, CancellationToken ct = default)
    {
        var models = State.Models.Count > 0
            ? State.Models.ToArray()
            : DefaultModels();
        return Task.FromResult(new ModelCatalogSnapshot(models, clock.GetUtcNow()));
    }

    public Task<ModelCard?> ResolveRoleAsync(ModelRole role, CancellationToken ct = default)
    {
        var models = State.Models.Count > 0 ? State.Models : [.. DefaultModels()];
        if (State.RoleDefaults.TryGetValue(role, out var defaultId))
        {
            var match = models.FirstOrDefault(m => string.Equals(m.Id.Value, defaultId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return Task.FromResult<ModelCard?>(match);
            }
        }

        return Task.FromResult<ModelCard?>(models.FirstOrDefault());
    }

    private static ModelCard[] DefaultModels() =>
    [
        new ModelCard(new ModelId("claude-sonnet-4-6"), AiProvider.Anthropic, "Claude Sonnet 4.6", "Claude", Where.Cloud, Abilities.Text | Abilities.Tools, Tier.Balanced),
        new ModelCard(new ModelId("gemini-2.5-flash"), AiProvider.Google, "Gemini 2.5 Flash", "Gemini", Where.Cloud, Abilities.Text | Abilities.Tools | Abilities.Vision, Tier.Fast),
    ];
}
