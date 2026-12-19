using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Rules;

namespace DigitalBrain.Capabilities.Connections;

internal static class ConnectionCredentialGuard
{
    public static void AssertZeroTokenReturnType<T>()
    {
        var type = typeof(T);
        if (type == typeof(Credential)
            || type == typeof(OAuthGrant)
            || type == typeof(SealedSecret)
            || type == typeof(SealedSecret[])
            || type == typeof(Dictionary<string, SealedSecret>)
            || type == typeof(IReadOnlyDictionary<string, SealedSecret>))
        {
            throw new InvalidOperationException("Zero-token auth enforcement: UseCredentialAsync may never return raw credentials or OAuth grants.");
        }
    }

    public static void AssertZeroTokenReturn<T>(T result, Credential credential)
    {
        AssertZeroTokenReturnType<T>();
        if (result is null || credential is null) { return; }
        if (result is Credential or OAuthGrant or SealedSecret or SealedSecret[] or Dictionary<string, SealedSecret> or IReadOnlyDictionary<string, SealedSecret>)
        {
            throw new InvalidOperationException("Zero-token auth enforcement: UseCredentialAsync may never return raw credentials or OAuth grants.");
        }
        if (result is string text && ((!string.IsNullOrEmpty(credential.Value) && text.Contains(credential.Value, StringComparison.Ordinal))
            || (!string.IsNullOrEmpty(credential.Refresh) && text.Contains(credential.Refresh, StringComparison.Ordinal))))
        {
            throw new InvalidOperationException("Zero-token auth enforcement: UseCredentialAsync result may not leak the unsealed credential value.");
        }
    }
}

public sealed record AuthMethodIsNotBrowserLogin(string ConnectorId, string AuthMethodId, bool IsBrowserLogin) : Rule("identity.auth-method-not-browser-login")
{
    public override bool Broken => IsBrowserLogin;
    public override string Message => $"Authentication method '{AuthMethodId}' of connector '{ConnectorId}' is a browser login; start it from the login route.";
}

public sealed record ConnectionIsConfigured(bool Configured) : Rule("identity.connection-configured")
{
    public override bool Broken => !Configured;
    public override string Message => "The connection is not configured.";
}

public sealed record BrainSealerIsAvailable(bool Available) : Rule("identity.brain-sealer-available")
{
    public override bool Broken => !Available;
    public override string Message => "Re-sealing a shared credential needs this machine's part keys.";
}

public sealed record AuthMethodIsOffered(string ConnectorId, string AuthMethodId, bool Offered) : Rule("identity.auth-method-offered")
{
    public override bool Broken => !Offered;
    public override string Message => $"Connector '{ConnectorId}' does not offer authentication method '{AuthMethodId}'.";
}
