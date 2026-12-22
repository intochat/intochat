using System.Text.Json;
using IntoChat.OS.Contracts;

namespace IntoChat.OS.Capabilities.Tools;

[Capability("tool", 1), NeuronAlias("tool")]
public interface ITool
{
    Task<JsonElement> Run(string tool, JsonElement args, CancellationToken ct);

    [ReadOnlyCall]
    Task<IReadOnlyList<string>> List();
}
