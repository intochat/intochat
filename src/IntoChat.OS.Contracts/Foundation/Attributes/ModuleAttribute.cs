namespace DigitalBrain.Modules;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ModuleAttribute(string id) : Attribute
{
    public string Id { get; } = id;
}
