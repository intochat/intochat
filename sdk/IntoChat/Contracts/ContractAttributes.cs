using System.Reflection;

namespace IntoChat.Contracts;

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

    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (Declared(contract) is { } direct) { return direct; }
        return AssemblyTypeRegistry.TryGetPreserved(contract, out var preserved)
            ? preserved.Type.GetInterfaces().Select(Declared).FirstOrDefault(static item => item is not null)
            : null;

        static string? Declared(Type candidate) => candidate.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
    }
}

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class DefaultNeuronKeyAttribute(string key) : Attribute
{
    public string Key { get; } = string.IsNullOrWhiteSpace(key)
        ? throw new ArgumentException("Default neuron key must not be empty.", nameof(key))
        : key;

    public static string? Of(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (Declared(contract) is { } direct) { return direct; }
        return AssemblyTypeRegistry.TryGetPreserved(contract, out var preserved)
            ? preserved.Type.GetInterfaces().Select(Declared).FirstOrDefault(static key => key is not null)
            : null;

        static string? Declared(Type type) => type.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;
    }
}

