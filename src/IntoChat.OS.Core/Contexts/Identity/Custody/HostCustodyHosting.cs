using System.Security.Cryptography;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.MacOs;
using IntoChat.OS.Host.Custody.Portable;
using IntoChat.OS.Host.Custody.Tpm2;
using IntoChat.OS.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Custody;

public static class HostCustodyHosting
{
    public const string PortablePassphraseConfigurationKey = "IntoChatOS:Custody:Passphrase";
    public const string PortablePassphraseEnvironmentVariable = "INTOCHAT_PORTABLE_PASSPHRASE";

    public static IServiceCollection AddHostMasterKeyCustody(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var runtimeOptions = RuntimeOptions.Resolve(services);
        var custodyRaw = configuration[runtimeOptions.CustodyConfigurationKey]
            ?? configuration[IntoChatOSNames.CustodyConfigurationKey];
        var topology = configuration[IntoChatOSNames.TopologyKey];
        var isSovereign = IntoChatOSNames.IsSovereignTopology(topology);
        var rawHome = configuration[IntoChatOSNames.HomeKey];

        MasterKeyCustodyKind? requestedKind = null;
        if (Enum.TryParse<MasterKeyCustodyKind>(custodyRaw, ignoreCase: true, out var parsedKind))
        {
            requestedKind = parsedKind;
        }
        else if (SovereignHome.IsAmnesicToken(rawHome))
        {
            requestedKind = MasterKeyCustodyKind.EphemeralRam;
        }
        else if (isSovereign && SovereignBootModes.TryParse(configuration[IntoChatOSNames.BootModeKey], out var bootMode))
        {
            requestedKind = bootMode switch
            {
                SovereignBootMode.Installed => MasterKeyCustodyKind.Tpm,
                SovereignBootMode.Portable => MasterKeyCustodyKind.PortableFido2,
                SovereignBootMode.Ephemeral or SovereignBootMode.Installer => MasterKeyCustodyKind.EphemeralRam,
                _ => null,
            };
        }
        else if (!string.IsNullOrWhiteSpace(rawHome)
            && SovereignHome.IsPathOnRemovableDrive(rawHome)
            && (!string.IsNullOrWhiteSpace(configuration[PortablePassphraseConfigurationKey])
                || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PortablePassphraseEnvironmentVariable))))
        {
            requestedKind = MasterKeyCustodyKind.PortableFido2;
        }

        if (requestedKind == MasterKeyCustodyKind.Tpm)
        {
            if (OperatingSystem.IsWindows())
            {
                RegisterWindowsTpmCustody(services);
            }
            else if (OperatingSystem.IsMacOS())
            {
                RegisterMacOsKeychainCustody(services);
            }
            else if (OperatingSystem.IsLinux())
            {
                services.RemoveAll<IMasterKeyCustody>();
                services.AddSingleton<IMasterKeyCustody>(static _ => DevTpmRm0Transport.IsAvailable()
                    ? new LinuxTpm2MasterKeyCustody()
                    : throw new InvalidOperationException("Linux TPM 2.0 Resource Manager (/dev/tpmrm0) is not available on this machine."));
            }
        }
        else if (requestedKind is null
            && OperatingSystem.IsMacOS()
            && string.IsNullOrWhiteSpace(configuration[IntoChatOSNames.MasterKeyConfigurationKey]))
        {
            RegisterMacOsKeychainCustody(services);
        }
        else if (requestedKind == MasterKeyCustodyKind.PortableFido2)
        {
            services.RemoveAll<IMasterKeyCustody>();
            services.TryAddSingleton(sp => EnrollOrUnlockPortableCustody(sp.GetService<IConfiguration>() ?? configuration, sp.GetService<IFido2HmacSecretProvider>()));
            services.AddSingleton<IMasterKeyCustody>(static sp => sp.GetRequiredService<PortableFido2Argon2Custody>());
        }
        else if (requestedKind == MasterKeyCustodyKind.EphemeralRam)
        {
            services.RemoveAll<IMasterKeyCustody>();
            services.TryAddSingleton<EphemeralRamMasterKeyCustody>();
            services.AddSingleton<IMasterKeyCustody>(static sp => sp.GetRequiredService<EphemeralRamMasterKeyCustody>());
        }

        return services;
    }

    public static PortableFido2Argon2Custody EnrollOrUnlockPortableCustody(
        IConfiguration configuration,
        IFido2HmacSecretProvider? fido2Provider = null,
        PortableCustodyKdfParameters? kdfOverride = null,
        bool enforceProductionFloor = true)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var home = SovereignHome.Resolve(configuration);
        var passphrase = configuration[PortablePassphraseConfigurationKey]
            ?? Environment.GetEnvironmentVariable(PortablePassphraseEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            throw new InvalidOperationException(
                $"PortableFido2 custody requires a passphrase via '{PortablePassphraseConfigurationKey}' or '{PortablePassphraseEnvironmentVariable}'.");
        }

        var headerPath = home.PortableCustodyHeaderPath;
        if (File.Exists(headerPath))
        {
            var json = File.ReadAllText(headerPath);
            var header = PortableFido2Argon2Custody.DeserializeHeaderJson(json);
            return PortableFido2Argon2Custody.Unlock(
                header,
                passphrase,
                fido2Provider,
                enforceProductionFloor: enforceProductionFloor);
        }

        var enrolled = PortableFido2Argon2Custody.EnrollNew(
            passphrase,
            kdfOverride,
            fido2Provider,
            enforceProductionFloor: enforceProductionFloor);
        if (!home.IsInMemory)
        {
            var dir = Path.GetDirectoryName(headerPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = headerPath + ".tmp";
            File.WriteAllText(tmp, enrolled.SerializeHeaderJson());
            File.Move(tmp, headerPath, overwrite: true);
        }

        return enrolled;
    }

    public static MasterKeyCustodyKind ResolveCustodyKind(IMasterKeyCustody custody)
    {
        ArgumentNullException.ThrowIfNull(custody);
        return custody switch
        {
            FileMasterKeyCustody => MasterKeyCustodyKind.File,
            ConfiguredMasterKeyCustody => MasterKeyCustodyKind.Configured,
            LinuxTpm2MasterKeyCustody => MasterKeyCustodyKind.Tpm,
            MacOsKeychainMasterKeyCustody => MasterKeyCustodyKind.Tpm,
            EphemeralRamMasterKeyCustody => MasterKeyCustodyKind.EphemeralRam,
            Portable.PortableFido2Argon2Custody => MasterKeyCustodyKind.PortableFido2,
            StrongBox.StrongBoxMasterKeyCustody => MasterKeyCustodyKind.StrongBox,
            _ when OperatingSystem.IsWindows() && custody is WindowsCngTpmMasterKeyCustody => MasterKeyCustodyKind.Tpm,
            _ => InferCustomHardwareCustodyKind(custody),
        };
    }

    private static MasterKeyCustodyKind InferCustomHardwareCustodyKind(IMasterKeyCustody custody)
    {
        var typeName = custody.GetType().Name;
        if (typeName.Contains("StrongBox", StringComparison.OrdinalIgnoreCase)
            || typeName.Contains("Titan", StringComparison.OrdinalIgnoreCase))
        {
            return MasterKeyCustodyKind.StrongBox;
        }

        if (typeName.Contains("Portable", StringComparison.OrdinalIgnoreCase)
            || typeName.Contains("Fido2", StringComparison.OrdinalIgnoreCase))
        {
            return MasterKeyCustodyKind.PortableFido2;
        }

        if (typeName.Contains("Ephemeral", StringComparison.OrdinalIgnoreCase))
        {
            return MasterKeyCustodyKind.EphemeralRam;
        }

        if (typeName.Contains("Tpm", StringComparison.OrdinalIgnoreCase))
        {
            return MasterKeyCustodyKind.Tpm;
        }

        return MasterKeyCustodyKind.Configured;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RegisterWindowsTpmCustody(IServiceCollection services)
    {
        services.RemoveAll<IMasterKeyCustody>();
        services.AddSingleton<IMasterKeyCustody>(static _ => WindowsCngTpmMasterKeyCustody.IsAvailable()
            ? new WindowsCngTpmMasterKeyCustody()
            : throw new InvalidOperationException("The Microsoft Platform Crypto Provider (TPM) is not available on this machine."));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("macos")]
    private static void RegisterMacOsKeychainCustody(IServiceCollection services)
    {
        services.RemoveAll<IMasterKeyCustody>();
        services.AddSingleton<IMasterKeyCustody>(static _ => MacOsKeychainMasterKeyCustody.IsAvailable()
            ? new MacOsKeychainMasterKeyCustody()
            : throw new InvalidOperationException("Apple Security.framework Keychain custody is only available on macOS."));
    }
}
