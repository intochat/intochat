namespace IntoChat.OS.State;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class ExportableStateAttribute : Attribute;
