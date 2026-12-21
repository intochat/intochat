using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Custody.StrongBox;
using IntoChat.OS.Host.Custody.Tpm2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Platform;

public static class BrainStoreCustody
{
    public static void Validate(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = services.GetRequiredService<IOptions<OsBrainStoreOptions>>().Value;
        var custody = services.GetRequiredService<IMasterKeyCustody>();
        var actualKind = HostCustodyHosting.ResolveCustodyKind(custody);
        var configuration = services.GetService<IConfiguration>();
        var isSovereign = IntoChatOSNames.IsSovereignTopology(configuration?[IntoChatOSNames.TopologyKey]);
        if (isSovereign)
        {
            ValidateSovereignStore(services, configuration, options, custody, actualKind);
        }

        ValidateDeclaredCustodyInstance(options.Custody, custody, actualKind, isSovereign);
    }

    private static void ValidateSovereignStore(
        IServiceProvider services,
        IConfiguration? configuration,
        OsBrainStoreOptions options,
        IMasterKeyCustody custody,
        MasterKeyCustodyKind actualKind)
    {
        if (custody is FileMasterKeyCustody or ConfiguredMasterKeyCustody or DpapiUserMasterKeyCustody or LinuxUserKeyringCustody)
        {
            throw new InvalidOperationException(
                "Sovereign OS forbids plaintext file, env-configured, or local user fallback custody; use TPM2, PortableFido2, EphemeralRam, or StrongBox.");
        }

        if (services.GetService<IMachineKeyProtector>() is KeyFileMachineKeyProtector)
        {
            throw new InvalidOperationException(
                "Sovereign OS forbids plaintext KeyFileMachineKeyProtector; machine credentials must be sealed through CustodyBackedMachineKeyProtector.");
        }

        var bootMode = SovereignBootModes.TryParse(configuration?[IntoChatOSNames.BootModeKey], out var parsedMode)
            ? parsedMode
            : SovereignBootMode.Installed;
        ValidateBootModeCustodyMatch(bootMode, options.Custody, actualKind, custody);
        if (OperatingSystem.IsLinux()
            && !string.IsNullOrWhiteSpace(options.Directory)
            && (Environment.ProcessId == 1 || options.Directory.StartsWith("/var/lib/intochat", StringComparison.Ordinal)))
        {
            StorageEncryptionVerifier.AssertLiveSystemEncryptedStateMount(options.Directory, bootMode);
        }
    }

    private static void ValidateDeclaredCustodyInstance(
        MasterKeyCustodyKind declared,
        IMasterKeyCustody custody,
        MasterKeyCustodyKind actualKind,
        bool isSovereign)
    {
        if (declared == MasterKeyCustodyKind.Tpm)
        {
            if (custody is ConfiguredMasterKeyCustody or FileMasterKeyCustody)
            {
                throw new InvalidOperationException("TPM custody requires an available hardware TPM 2.0 or Windows Platform Crypto Provider.");
            }

            if (isSovereign && custody is DpapiUserMasterKeyCustody or LinuxUserKeyringCustody)
            {
                throw new InvalidOperationException("Sovereign OS TPM custody requires a hardware TPM 2.0 or Windows Platform Crypto Provider.");
            }
        }

        if (declared == MasterKeyCustodyKind.PortableFido2 && custody is not PortableFido2Argon2Custody && actualKind != MasterKeyCustodyKind.PortableFido2)
        {
            throw new InvalidOperationException("PortableFido2 custody requires an unlocked PortableFido2Argon2Custody instance.");
        }

        if (declared == MasterKeyCustodyKind.EphemeralRam && custody is not EphemeralRamMasterKeyCustody && actualKind != MasterKeyCustodyKind.EphemeralRam)
        {
            throw new InvalidOperationException("EphemeralRam custody requires an active mlock()ed EphemeralRamMasterKeyCustody instance.");
        }

        if (declared == MasterKeyCustodyKind.StrongBox && custody is not StrongBoxMasterKeyCustody && actualKind != MasterKeyCustodyKind.StrongBox)
        {
            throw new InvalidOperationException("StrongBox custody requires an active hardware StrongBoxMasterKeyCustody instance.");
        }
    }

    public static void ValidateBootModeCustodyMatch(
        SovereignBootMode bootMode,
        MasterKeyCustodyKind declaredKind,
        MasterKeyCustodyKind actualKind,
        IMasterKeyCustody? custodyInstance = null)
    {
        if (declaredKind is MasterKeyCustodyKind.File or MasterKeyCustodyKind.Configured
            || actualKind is MasterKeyCustodyKind.File or MasterKeyCustodyKind.Configured)
        {
            throw new InvalidOperationException(
                $"Sovereign OS mode '{bootMode}' refuses degraded custody (declared={declaredKind}, actual={actualKind}).");
        }

        switch (bootMode)
        {
            case SovereignBootMode.Installed:
                ValidateInstalledBootMode(declaredKind, actualKind, custodyInstance);
                break;
            case SovereignBootMode.Portable when declaredKind != MasterKeyCustodyKind.PortableFido2 || actualKind != MasterKeyCustodyKind.PortableFido2:
                throw new InvalidOperationException($"Sovereign OS Portable mode requires PortableFido2 custody, got declared={declaredKind}, actual={actualKind}.");
            case SovereignBootMode.Ephemeral or SovereignBootMode.Installer when declaredKind != MasterKeyCustodyKind.EphemeralRam || actualKind != MasterKeyCustodyKind.EphemeralRam:
                throw new InvalidOperationException($"Sovereign OS {bootMode} mode requires EphemeralRam custody, got declared={declaredKind}, actual={actualKind}.");
        }
    }

    private static void ValidateInstalledBootMode(MasterKeyCustodyKind declaredKind, MasterKeyCustodyKind actualKind, IMasterKeyCustody? custodyInstance)
    {
        if (declaredKind is not (MasterKeyCustodyKind.Tpm or MasterKeyCustodyKind.StrongBox) || actualKind != declaredKind)
        {
            throw new InvalidOperationException(
                $"Sovereign OS Installed mode requires hardware Tpm or StrongBox custody, got declared={declaredKind}, actual={actualKind}.");
        }

        if (declaredKind == MasterKeyCustodyKind.Tpm && custodyInstance is not null)
        {
            var validTpmImpl = (OperatingSystem.IsWindows() && custodyInstance is WindowsCngTpmMasterKeyCustody)
                || custodyInstance is LinuxTpm2MasterKeyCustody
                || actualKind == MasterKeyCustodyKind.Tpm;
            if (!validTpmImpl)
            {
                throw new InvalidOperationException("Installed Sovereign OS mode requires LinuxTpm2MasterKeyCustody or WindowsCngTpmMasterKeyCustody.");
            }
        }
    }
}
