using System.Reflection;

namespace DigitalBrain.Contracts;

/// <summary>The rename-safe type name: the signal id and the type name written into persisted polymorphic payloads.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum, Inherited = false)]
public sealed class NeuronAliasAttribute(string alias) : Attribute
{
    /// <summary>The frozen alias.</summary>
    public string Alias { get; } = alias;

    /// <summary>Earlier aliases and full type names this contract answered to; read, never written.</summary>
    public string[] Formerly { get; init; } = [];
}

/// <summary>The neuron type an interface resolves to by default.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DefaultNeuronTypeAttribute(string type) : Attribute
{
    /// <summary>The default neuron type name.</summary>
    public string Type { get; } = type;

    /// <summary>
    /// The neuron type <paramref name="contract"/> resolves to: its own attribute, else the first on an interface it extends;
    /// null when none declares one.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return Declared(contract) ?? contract.GetInterfaces().Select(Declared).FirstOrDefault(static item => item is not null);

        static string? Declared(Type candidate) => candidate.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
    }
}

/// <summary>The canonical neuron key an interface resolves to when a caller omits the key (e.g. <c>brain.Get&lt;ITasks&gt;()</c>).</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DefaultNeuronKeyAttribute(string key) : Attribute
{
    /// <summary>The default neuron key.</summary>
    public string Key { get; } = string.IsNullOrWhiteSpace(key)
        ? throw new ArgumentException("Default neuron key must not be empty.", nameof(key))
        : key;

    /// <summary>
    /// The one rule for the key <paramref name="contract"/> resolves to when a caller omits one: its own attribute, else the first
    /// on an interface it extends; null when none declares one.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return Declared(contract) ?? contract.GetInterfaces().Select(Declared).FirstOrDefault(static key => key is not null);

        static string? Declared(Type type) => type.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;
    }
}

/// <summary>The call may run while another turn of the same neuron is in progress.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class InterleavesAttribute : Attribute;

/// <summary>The call does not change state, so read-only calls may interleave with each other.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ReadOnlyCallAttribute : Attribute;

/// <summary>The caller does not wait for completion.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class OneWayCallAttribute : Attribute;

/// <summary>The call's response timeout.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class CallTimeoutAttribute : Attribute
{
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="milliseconds"/> is not positive.</exception>
    public CallTimeoutAttribute(int milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(milliseconds);
        Milliseconds = milliseconds;
    }

    /// <summary>The timeout in milliseconds.</summary>
    public int Milliseconds { get; }

    /// <summary>The timeout.</summary>
    public TimeSpan Timeout => TimeSpan.FromMilliseconds(Milliseconds);
}

/// <summary>Declares a universal entity capability identifier satisfied dynamically by bound module, MCP, or CLI adapters.</summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class EntityContractAttribute(string entityId) : Attribute
{
    /// <summary>Canonical entity capability identifier (for example <c>"entity.docs.official"</c>).</summary>
    public string EntityId { get; } = string.IsNullOrWhiteSpace(entityId)
        ? throw new ArgumentException("Entity id must not be empty.", nameof(entityId))
        : entityId;
}

