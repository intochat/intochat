using System.Text.Json;
using DigitalBrain.Contracts;

namespace DigitalBrain.Units;

[NeuronAlias("synapse.state")]
public interface IStateReader
{
    [ReadOnlyCall]
    Task<JsonElement> Read(string alias);
}
