using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Vault;

namespace IntoChat.Apps.Tests.Unit.Settings;

// The host vault as Settings sees it: a secret:// reference the shell sealed resolves to its value.
internal sealed class ReferenceSecretVaultPort : ISecretVaultPort
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public bool ThrowOnResolve { get; init; }
    public int ResolveCalls { get; private set; }

    public void SetSecret(string reference, string value) => _values[reference] = value;

    public Task<SecretVaultResult> Set(string name, string label, string value, CancellationToken cancellationToken) => Task.FromResult(SecretVaultResult.Denied);

    public Task<SecretVaultStatus> Remove(string name, CancellationToken cancellationToken) => Task.FromResult(SecretVaultStatus.Ok);

    public Task<SecretVaultResult> Resolve(SecretRef secret, CancellationToken cancellationToken)
    {
        ResolveCalls++;
        if (ThrowOnResolve) { throw new InvalidOperationException("The vault must not be opened."); }
        return Task.FromResult(_values.TryGetValue(secret.Reference, out var value) ? SecretVaultResult.Resolved(value) : SecretVaultResult.NotFound);
    }
}

internal sealed class RecordingBrainVault : IVault
{
    private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);

    public void Seal(string providerId, string value = "sealed") => _secrets[IVault.ProviderSecret(providerId)] = value;

    public Task<SecretRef> Set(string name, string label, string value)
    {
        _secrets[name] = value;
        return Task.FromResult(new SecretRef { Reference = $"secret://local/{name}", Label = label, Status = SecretStatus.Set });
    }

    public Task Remove(string name) { _secrets.Remove(name); return Task.CompletedTask; }

    public Task<SecretMetadata[]> List() =>
        Task.FromResult<SecretMetadata[]>([.. _secrets.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(k => new SecretMetadata(k, k, null, default))]);

    public Task<string> Resolve(SecretRef secret) =>
        Task.FromResult(_secrets.TryGetValue(secret.Reference[(secret.Reference.LastIndexOf('/') + 1)..], out var v) ? v : throw new InvalidOperationException("Not found."));

    public Task<string[]> Values() => Task.FromResult<string[]>([.. _secrets.Values]);
    public Task<long> Version() => Task.FromResult((long)_secrets.Count);
}
