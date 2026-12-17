namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// macOS Login Keychain outer envelope strategy for Rust <c>pin-vault4</c>.
/// Binds <c>PIN_VAULT_KEYCHAIN_SERVICE=io.intochat.os.pinvault</c> and <c>PIN_VAULT_HOME</c>.
/// </summary>
public sealed class MacOsKeychainPinVaultAdapter : IPinVaultOuterEnvStrategy
{
    public const string DefaultKeychainService = "io.intochat.os.pinvault";
    public const string KeychainServiceEnvironmentVariable = "PIN_VAULT_KEYCHAIN_SERVICE";

    private readonly string _keychainService;

    public MacOsKeychainPinVaultAdapter(string keychainService = DefaultKeychainService)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keychainService);
        _keychainService = keychainService.Trim();
    }

    public string StrategyName => "macos-keychain";

    public void ApplyEnvironment(IDictionary<string, string?> environment, string pinVaultHome)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(pinVaultHome);

        environment[PinVaultBinaryResolver.PinVaultHomeEnvVar] = pinVaultHome.Trim();
        environment[KeychainServiceEnvironmentVariable] = _keychainService;
        environment.Remove("PIN_VAULT_WRAP");
    }
}
