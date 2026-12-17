namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Windows native Win32 DPAPI outer seal strategy for Rust <c>pin-vault4</c>.
/// Configures <c>PIN_VAULT_HOME</c> and <c>PIN_VAULT_OUTER_BACKEND=dpapi</c> so Rust <c>pin-vault</c>
/// seals its outer vault envelope directly under the local Windows user DPAPI master key.
/// </summary>
public sealed class WindowsDpapiPinVaultAdapter : IPinVaultOuterEnvStrategy
{
    public const string OuterBackendEnvironmentVariable = "PIN_VAULT_OUTER_BACKEND";
    public const string DpapiBackendValue = "dpapi";

    public string StrategyName => "windows-dpapi";

    public void ApplyEnvironment(IDictionary<string, string?> environment, string pinVaultHome)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(pinVaultHome);

        environment[PinVaultBinaryResolver.PinVaultHomeEnvVar] = pinVaultHome.Trim();
        environment[OuterBackendEnvironmentVariable] = DpapiBackendValue;
        environment.Remove("PIN_VAULT_WRAP");
        environment.Remove(MacOsKeychainPinVaultAdapter.KeychainServiceEnvironmentVariable);
    }
}
