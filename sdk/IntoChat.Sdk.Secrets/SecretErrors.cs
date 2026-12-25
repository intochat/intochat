using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Capabilities.Secrets;

[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Contract errors carry a name and a code only.")]
public abstract class SecretException : Exception
{
    protected SecretException(string code, string name, Exception? innerException)
        : base($"secret {code}: {Validate(name)}", innerException)
    {
        Code = code;
        Name = name;
    }

    public string Code { get; }

    public string Name { get; }

    private static string Validate(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name;
    }
}

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract error names.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Contract errors carry a name and a code only.")]
public sealed class SecretNotFound(string name, Exception? innerException = null) : SecretException("not-found", name, innerException);

[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "Contract error names.")]
[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Contract errors carry a name and a code only.")]
public sealed class SecretDenied(string name, Exception? innerException = null) : SecretException("denied", name, innerException);

[SuppressMessage("Design", "CA1032:Implement standard exception constructors", Justification = "Typed missing-secret exception for Ring-0 custody and credential request cards.")]
public sealed class SecretNotConfiguredException(string secretKey, string? label = null)
    : InvalidOperationException($"Secret '{label ?? secretKey}' ({secretKey}) is not configured.")
{
    public string SecretKey { get; } = secretKey;

    public string? Label { get; } = label;
}
