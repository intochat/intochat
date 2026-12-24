using System.Reflection;
using IntoChat.Contracts;
using IntoChat.UI;
using Microsoft.Extensions.Logging;
using Orleans.Runtime;

namespace IntoChat.Apps;

public abstract class WorkbenchScreenBase<TState> : ScreenGrainBase<TState>
    where TState : class, new()
{
    protected WorkbenchScreenBase(IPersistentState<TState> state) : base(state) { }
    protected WorkbenchScreenBase() { }

    protected virtual string Title => GetType().GetCustomAttribute<ScreenAttribute>(inherit: false)?.Title ?? GetType().Name;
    protected abstract Node RenderNode(TState state);
    protected sealed override View Render(TState state) => new(Title, RenderNode(state));

    public View PreviewView(TState state) => Preview(state);
    protected Task<bool> ApplyDecisionAsync(Decision<TState> decision) => Apply(decision);

    protected T? TryNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && HasContract(type)
            ? Get<T>(new NeuronId(Id.Brain, type, key))
            : null;
    }

    protected T? TrySystemNeuron<T>(string neuronType, string key) where T : class
        => !HasContract(neuronType)
            ? null
            : GetAnyBrain<T>(new NeuronId(new BrainId("system"), neuronType, key));

    protected T? GetOptional<T>(string key, ILogger logger) where T : class
    {
        ArgumentNullException.ThrowIfNull(logger);
        return TryNeuron<T>(key);
    }

    protected async Task FollowOptionalAsync<TNeuron, TSignal>(string key, ILogger logger)
        where TNeuron : class
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(logger);
        var type = DefaultNeuronTypeAttribute.Of(typeof(TNeuron));
        if (type is not null && HasContract(type)) { await Follow<TNeuron, TSignal>(key); }
    }

    protected BrainId? ResolveBrainId()
        => IsAttached ? Id.Brain : null;

    protected DateTimeOffset CurrentUtcNow(TimeProvider? overrideTime = null)
        => (overrideTime ?? (IsAttached ? Clock : TimeProvider.System)).GetUtcNow();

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
