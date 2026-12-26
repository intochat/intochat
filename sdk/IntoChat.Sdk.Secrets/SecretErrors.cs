using System.Diagnostics.CodeAnalysis;

namespace IntoChat.Sdk.Secrets;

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
public sealed class SecretNotConfiguredException : InvalidOperationException
{
    public SecretNotConfiguredException()
        : base("Required secret is not configured.")
    {
    }

    public SecretNotConfiguredException(string secretKey, string? label = null)
        : base($"Secret '{label ?? secretKey}' ({secretKey}) is not configured.")
    {
        SecretKey = secretKey;
        Label = label;
    }

    public SecretNotConfiguredException(string secretKey, Exception innerException)
        : base($"Required secret '{secretKey}' is not configured.", innerException)
    {
        SecretKey = secretKey;
    }

    public string SecretKey { get; } = string.Empty;

    public string? Label { get; }
}
