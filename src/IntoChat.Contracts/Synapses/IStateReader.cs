using System.Text.Json;
using IntoChat.Contracts;

namespace IntoChat.Units;

[NeuronAlias("synapse.state")]
public interface IStateReader
{
    [ReadOnlyCall]
    Task<JsonElement> Read(string alias);
}
