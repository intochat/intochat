using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps;

public abstract class WorkbenchScreenBase<TState> : AggregateScreen<TState>
    where TState : class, new()
{
    protected T? TryNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    protected T? TrySystemNeuron<T>(string neuronType, string key) where T : class
        => Context.ClassOf(neuronType) is null
            ? null
            : Brain.Get<T>(new NeuronId(new BrainId("system"), neuronType, key));

    protected async Task FollowChildrenAsync<TControl, TSignal>(params string[] keys)
        where TControl : class, IScreen
        where TSignal : Signal
    {
        foreach (var key in keys)
        {
            await FollowChild<TControl, TSignal>(key);
        }
    }
}
