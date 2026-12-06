using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;

namespace IntoChat.Muncly;

/// <summary>Resolved Muncly browser login credentials. Never logs plaintext password.</summary>
public sealed record MunclyBrowserLogin(string Username, string Password)
{
    public override string ToString() => Username;
}

/// <summary>
/// Resolves Muncly CRM PAT and browser login credentials on demand through <see cref="ICredentialVault"/>
/// using <see cref="MunclyOptions.PatSecretRef"/> and <see cref="MunclyOptions.LoginSecretRefPrefix"/>.
/// </summary>
public sealed class MunclyCredentialResolver(ICredentialVault vault, MunclyOptions options)
{
    public ValueTask<string?> ResolvePatAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.PatSecretRef))
        {
            return ValueTask.FromResult<string?>(null);
        }

        return vault.ResolveAsync(new SecretRef(options.PatSecretRef), cancellationToken);
    }

    public async ValueTask<MunclyBrowserLogin?> ResolveBrowserLoginAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.LoginSecretRefPrefix))
        {
            return null;
        }

        var prefix = options.LoginSecretRefPrefix.Trim().TrimEnd('/');
        var username = await vault.ResolveAsync(new SecretRef($"{prefix}/username"), cancellationToken).ConfigureAwait(false);
        var password = await vault.ResolveAsync(new SecretRef($"{prefix}/password"), cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        return new MunclyBrowserLogin(username, password);
    }
}
