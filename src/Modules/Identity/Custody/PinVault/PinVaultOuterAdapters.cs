namespace IntoChat.OS.Host.Custody.PinVault;

public interface IPinVaultOuterEnvStrategy
{
    string StrategyName { get; }

    void ApplyEnvironment(IDictionary<string, string?> environment, string pinVaultHome);
}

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
        environment.Remove(SovereignCustodyWrapPinVaultAdapter.WrapEnvironmentVariable);
    }
}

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
        environment.Remove(SovereignCustodyWrapPinVaultAdapter.WrapEnvironmentVariable);
        environment.Remove(MacOsKeychainPinVaultAdapter.KeychainServiceEnvironmentVariable);
    }
}

public sealed class SovereignCustodyWrapPinVaultAdapter : IPinVaultOuterEnvStrategy
{
    public const string WrapEnvironmentVariable = "PIN_VAULT_WRAP";

    private readonly string _kernelExecutablePath;

    public SovereignCustodyWrapPinVaultAdapter(string? kernelExecutablePath = null)
    {
        _kernelExecutablePath = string.IsNullOrWhiteSpace(kernelExecutablePath)
            ? (Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "IntoChat.OS.Kernel"))
            : kernelExecutablePath.Trim();
    }

    public string StrategyName => "sovereign-custody-wrap";

    public string WrapCommand => FormatWrapCommand(_kernelExecutablePath);

    public void ApplyEnvironment(IDictionary<string, string?> environment, string pinVaultHome)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentException.ThrowIfNullOrWhiteSpace(pinVaultHome);

        environment[PinVaultBinaryResolver.PinVaultHomeEnvVar] = pinVaultHome.Trim();
        environment[WrapEnvironmentVariable] = WrapCommand;
        environment.Remove(MacOsKeychainPinVaultAdapter.KeychainServiceEnvironmentVariable);
        environment.Remove(WindowsDpapiPinVaultAdapter.OuterBackendEnvironmentVariable);
    }

    public static string FormatWrapCommand(string kernelExecutablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kernelExecutablePath);
        var trimmed = kernelExecutablePath.Trim().Trim('"');
        return trimmed.Contains(' ', StringComparison.Ordinal)
            ? $"\"{trimmed}\" {PinVaultCliLauncher.CustodyWrapFlag}"
            : $"{trimmed} {PinVaultCliLauncher.CustodyWrapFlag}";
    }
}
