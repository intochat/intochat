using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
namespace IntoChat.Sdk.AI.Models;

public interface IModelProvider
{
    string ProviderId { get; }
    ValueTask<IReadOnlyList<ModelCard>> ListModelsAsync(CancellationToken ct = default);
}
