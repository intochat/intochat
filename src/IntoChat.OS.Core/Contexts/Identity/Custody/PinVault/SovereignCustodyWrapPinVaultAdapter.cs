namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Sovereign Bare-Metal TPM2 / Portable FIDO2 outer envelope strategy for Rust <c>pin-vault4</c>.
/// Configures <c>PIN_VAULT_WRAP="&lt;KernelExe&gt; --custody-wrap"</c> so Rust <c>pin-vault</c> wraps
/// and unwraps its outer envelope via <see cref="PinVaultCliLauncher.RunCustodyWrapAsync"/>.
/// </summary>
public sealed class SovereignCustodyWrapPinVaultAdapter : IPinVaultOuterEnvStrategy
{
    public const string WrapEnvironmentVariable = "PIN_VAULT_WRAP";

    private readonly string _kernelExecutablePath;

    public SovereignCustodyWrapPinVaultAdapter(string? kernelExecutablePath = null)
    {
        var resolved = string.IsNullOrWhiteSpace(kernelExecutablePath)
            ? (Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "IntoChat.OS.Kernel"))
            : kernelExecutablePath.Trim();
        _kernelExecutablePath = resolved;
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
