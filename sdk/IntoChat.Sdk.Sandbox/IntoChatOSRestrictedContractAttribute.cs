namespace IntoChat.Contracts;

/// <summary>
/// Marks a contract assembly or contract type as restricted to Ring-0/Kernel identity and custody
/// surfaces. Sandbox script compilers and <c>PeAssemblyVerifier</c> reject any untrusted script
/// or plugin that references a contract annotated with this attribute.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Interface | AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class IntoChatOSRestrictedContractAttribute : Attribute
{
    public IntoChatOSRestrictedContractAttribute(string? reason = null)
    {
        Reason = reason;
    }

    public string? Reason { get; }
}
