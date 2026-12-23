namespace IntoChat.Modules.AI.Models;

public interface IModelProvider
{
    string ProviderId { get; }
    ValueTask<IReadOnlyList<ModelCard>> ListModelsAsync(CancellationToken ct = default);
}
