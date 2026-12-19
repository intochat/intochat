using System.Reflection;

namespace DigitalBrain.Contracts;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum, Inherited = false)]
public sealed class NeuronAliasAttribute(string alias) : Attribute
{
    public string Alias { get; } = alias;

    public string[] Formerly { get; init; } = [];
}

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DefaultNeuronTypeAttribute(string type) : Attribute
{
    public string Type { get; } = type;

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return Declared(contract) ?? contract.GetInterfaces().Select(Declared).FirstOrDefault(static item => item is not null);

        static string? Declared(Type candidate) => candidate.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
    }
}

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DefaultNeuronKeyAttribute(string key) : Attribute
{
    public string Key { get; } = string.IsNullOrWhiteSpace(key)
        ? throw new ArgumentException("Default neuron key must not be empty.", nameof(key))
        : key;

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return Declared(contract) ?? contract.GetInterfaces().Select(Declared).FirstOrDefault(static key => key is not null);

        static string? Declared(Type type) => type.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;
    }
}

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class InterleavesAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ReadOnlyCallAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class OneWayCallAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class CallTimeoutAttribute : Attribute
{
    public CallTimeoutAttribute(int milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(milliseconds);
        Milliseconds = milliseconds;
    }

    public int Milliseconds { get; }

    public TimeSpan Timeout => TimeSpan.FromMilliseconds(Milliseconds);
}

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class EntityContractAttribute(string entityId) : Attribute
{
    public string EntityId { get; } = string.IsNullOrWhiteSpace(entityId)
        ? throw new ArgumentException("Entity id must not be empty.", nameof(entityId))
        : entityId;
}

