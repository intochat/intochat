using Orleans.Concurrency;
using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Sdk.Tools;

[Capability("tool", 1), NeuronAlias("tool")]
public interface ITool
{
    Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct);

    [ReadOnly]
    Task<IReadOnlyList<string>> List();
}
