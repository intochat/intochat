namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Platform-native outer envelope custody adapter for Rust <c>pin-vault4</c>:
/// macOS Login Keychain (<c>PIN_VAULT_KEYCHAIN_SERVICE</c>), Windows Win32 DPAPI,
/// or Sovereign Bare-Metal TPM2/FIDO2 (<c>PIN_VAULT_WRAP</c>).
/// </summary>
public interface IPinVaultOuterEnvStrategy
{
    string StrategyName { get; }

    void ApplyEnvironment(IDictionary<string, string?> environment, string pinVaultHome);
}
