namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SignalAttribute(string alias) : Attribute
{
    public string Alias { get; } = alias;
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EphemeralSignalAttribute : Attribute;

[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class CapabilityAttribute(string name, int version) : Attribute
{
    public string Name { get; } = name;

    public int Version { get; } = version;

    public DigitalBrain.Capabilities.CapabilityId Id => new(Name, Version);
}
