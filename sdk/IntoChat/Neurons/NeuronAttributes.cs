namespace IntoChat.Neurons;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NeuronAttribute(string type) : Attribute
{
    public string Type { get; } = type;

    public string? State { get; init; }
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class OnAttribute : Attribute
{
    public OnAttribute() { }
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StatelessNeuronAttribute : Attribute;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ReactsAttribute(Type source, Type signal) : Attribute
{
    public Type Source { get; } = source;

    public Type Signal { get; } = signal;
}
