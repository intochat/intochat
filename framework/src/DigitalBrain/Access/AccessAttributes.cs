using DigitalBrain.Neurons;

namespace DigitalBrain.Access;

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method, Inherited = false)]
public abstract class AccessAttribute : Attribute;

public sealed class PublicAttribute : AccessAttribute;

public sealed class SharedAttribute : AccessAttribute;

public sealed class PerAccountAttribute : AccessAttribute;

public sealed class InternalAttribute : AccessAttribute;

[AttributeUsage(AttributeTargets.Interface | AttributeTargets.Method, Inherited = false)]
public sealed class PersonOnlyAttribute(string? reason = null) : Attribute
{
    public string? Reason { get; } = reason;
}
