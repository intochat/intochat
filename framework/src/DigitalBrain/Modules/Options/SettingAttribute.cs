using DigitalBrain.Neurons;

namespace DigitalBrain.Modules.Options;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Property, AllowMultiple = true, Inherited = false)]
public sealed class SettingAttribute(string? name = null) : Attribute
{
    public string? Name { get; } = name;
    public string? Integration { get; init; }
    public bool Optional { get; init; }
    public bool Required { get; init; }
}
