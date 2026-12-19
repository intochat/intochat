namespace DigitalBrain;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class StateAttribute(string alias) : Attribute
{
    public string Alias { get; } = alias;
}
