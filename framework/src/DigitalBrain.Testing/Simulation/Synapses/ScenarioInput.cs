using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing.Synapses;

[NeuronAlias(ScenarioInput.Alias)]
internal interface IScenarioInput
{
    Task Publish(string alias, JsonElement payload);
}

internal sealed record ScenarioInputState(int Published = 0)
{
    public ScenarioInputState() : this(0) { }
}

[Neuron(Alias)]
internal sealed class ScenarioInput : Neuron<ScenarioInputState>, IScenarioInput
{
    internal const string Alias = "scenario.input";

    public Task Publish(string alias, JsonElement payload) =>
        Save(State with { Published = State.Published + 1 }, new EmittedSignal(alias, payload.Clone()));
}
