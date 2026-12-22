using System.Text.Json;
using IntoChat.OS.Contracts;

namespace IntoChat.OS.Units;

[NeuronAlias("synapse.state")]
public interface IStateReader
{
    [ReadOnlyCall]
    Task<JsonElement> Read(string alias);
}
