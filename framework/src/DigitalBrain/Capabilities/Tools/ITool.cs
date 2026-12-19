using System.Text.Json;
using DigitalBrain.Contracts;

namespace DigitalBrain.Capabilities.Tools;

[Capability("tool", 1), NeuronAlias("tool")]
public interface ITool
{
    Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct);

    [ReadOnlyCall]
    Task<IReadOnlyList<string>> List();
}
