using System.Text.Json.Serialization;

namespace DigitalBrain.Components;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(Local), "local")]
[JsonDerivedType(typeof(Connection), "connection")]
[JsonDerivedType(typeof(Offered), "offered")]
[JsonDerivedType(typeof(NeuronType), "type")]
public abstract record BindingTarget
{
    private BindingTarget() { }

    public sealed record Local(NeuronId Neuron) : BindingTarget;

    public sealed record Connection(string ConnectionKey) : BindingTarget;

    public sealed record Offered(BrainId Owner, NeuronId Neuron) : BindingTarget;

    public sealed record NeuronType(string TypeName) : BindingTarget;
}

public sealed record Binding(string Slot, BindingTarget Target);
