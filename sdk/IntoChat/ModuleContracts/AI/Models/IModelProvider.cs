using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace IntoChat.Modules.AI.Models;

public interface IModelProvider
{
    string ProviderId { get; }
    ValueTask<IReadOnlyList<ModelCard>> ListModelsAsync(CancellationToken ct = default);
}
