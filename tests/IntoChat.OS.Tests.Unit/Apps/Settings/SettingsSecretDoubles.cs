using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Secrets;
using IntoChat.OS.Modules.Identity.Contracts.Entries;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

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

// Identity's key status as Settings sees it: the provider ids whose keys are sealed, nothing more.
internal sealed class RecordingProviderKeyStatus : IBrainProviderKeyStatus
{
    private readonly HashSet<string> _sealed = new(StringComparer.Ordinal);

    public int Reads { get; private set; }

    public void Seal(string providerId) => _sealed.Add(providerId);

    public Task<string[]> Configured(string brainId, CancellationToken cancellationToken = default)
    {
        Reads++;
        return Task.FromResult<string[]>([.. _sealed]);
    }
}
