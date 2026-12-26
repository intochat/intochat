namespace IntoChat.Sdk.Secrets;

public interface ISecretStatus
{
    ValueTask<bool> IsConfiguredAsync(BrainId brain, string secretKey, CancellationToken ct = default);
}

public sealed class SecretNotConfiguredException : InvalidOperationException
{
    public SecretNotConfiguredException()
        : base("Required secret is not configured.")
    {
    }

    public SecretNotConfiguredException(string secretKey)
        : base($"Required secret '{secretKey}' is not configured.")
    {
        SecretKey = secretKey;
    }

    public SecretNotConfiguredException(string secretKey, Exception innerException)
        : base($"Required secret '{secretKey}' is not configured.", innerException)
    {
        SecretKey = secretKey;
    }

    public string SecretKey { get; } = string.Empty;
}
