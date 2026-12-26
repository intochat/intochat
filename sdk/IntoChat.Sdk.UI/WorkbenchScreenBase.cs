using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Sdk.UI.Host;
using System.Reflection;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Microsoft.Extensions.Logging;
using Orleans.Runtime;

namespace IntoChat.Sdk.UI;

public abstract class WorkbenchScreenBase<TState> : Screen<TState>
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
        return type is not null && this.HasContract(type)
            ? ResolveContract<T>(new NeuronId(Id.Brain, type, key))
            : null;
    }

    protected T? TrySystemNeuron<T>(string neuronType, string key) where T : class
        => !this.HasContract(neuronType)
            ? null
            : ResolveContract<T>(new NeuronId(new BrainId("system"), neuronType, key));

    protected T? GetOptional<T>(string key, ILogger logger) where T : class
    {
        ArgumentNullException.ThrowIfNull(logger);
        return TryNeuron<T>(key);
    }

    protected BrainId? ResolveBrainId()
        => IsAttached ? Id.Brain : null;

    protected DateTimeOffset CurrentUtcNow(TimeProvider? overrideTime = null)
        => (overrideTime ?? (IsAttached ? Clock : TimeProvider.System)).GetUtcNow();
}
