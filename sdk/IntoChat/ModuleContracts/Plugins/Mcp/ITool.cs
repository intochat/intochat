using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Capabilities.Tools;

[Capability("tool", 1), NeuronAlias("tool")]
public interface ITool
{
    Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct);

    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<string>> List();
}
