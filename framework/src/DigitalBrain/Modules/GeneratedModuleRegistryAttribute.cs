namespace DigitalBrain.Modules;

[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class GeneratedModuleRegistryAttribute : Attribute;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class RegisteredModuleAttribute(Type moduleType) : Attribute
{
    public Type ModuleType { get; } = moduleType ?? throw new ArgumentNullException(nameof(moduleType));
}
