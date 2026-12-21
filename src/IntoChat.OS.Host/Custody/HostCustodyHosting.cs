using System.Runtime.Versioning;
using DigitalBrain.Identity.Local.Custody;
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

        var requestedKind = ResolveRequestedKind(services, configuration);
        var isSovereign = IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey]);
        var hasConfiguredMasterKey = !string.IsNullOrWhiteSpace(configuration[IntoChatOSNames.MasterKeyConfigurationKey]);
        var usesLocalDefaults = IntoChatOSNames.UsesLocalModuleDefaults(configuration[IntoChatOSNames.TopologyKey]);
        if (requestedKind == MasterKeyCustodyKind.Tpm
            || (requestedKind is null && !hasConfiguredMasterKey && usesLocalDefaults))
        {
            RegisterPlatformTpmCustody(services, configuration, isSovereign);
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

    private static MasterKeyCustodyKind? ResolveRequestedKind(IServiceCollection services, IConfiguration configuration)
    {
        var runtimeOptions = RuntimeOptions.Resolve(services);
        var custodyRaw = configuration[runtimeOptions.CustodyConfigurationKey]
            ?? configuration[IntoChatOSNames.CustodyConfigurationKey];
        if (Enum.TryParse<MasterKeyCustodyKind>(custodyRaw, ignoreCase: true, out var parsedKind))
        {
            return parsedKind;
        }

        var rawHome = configuration[IntoChatOSNames.HomeKey];
        if (SovereignHome.IsAmnesicToken(rawHome))
        {
            return MasterKeyCustodyKind.EphemeralRam;
        }

        return ResolveKindFromBootOrPortable(configuration, rawHome);
    }

    private static MasterKeyCustodyKind? ResolveKindFromBootOrPortable(IConfiguration configuration, string? rawHome)
    {
        if (IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey])
            && SovereignBootModes.TryParse(configuration[IntoChatOSNames.BootModeKey], out var bootMode))
        {
            return bootMode switch
            {
                SovereignBootMode.Installed => MasterKeyCustodyKind.Tpm,
                SovereignBootMode.Portable => MasterKeyCustodyKind.PortableFido2,
                SovereignBootMode.Ephemeral or SovereignBootMode.Installer => MasterKeyCustodyKind.EphemeralRam,
                _ => null,
            };
        }

        if (!string.IsNullOrWhiteSpace(rawHome)
            && SovereignHome.IsPathOnRemovableDrive(rawHome)
            && (!string.IsNullOrWhiteSpace(configuration[PortablePassphraseConfigurationKey])
                || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PortablePassphraseEnvironmentVariable))))
        {
            return MasterKeyCustodyKind.PortableFido2;
        }

        return null;
    }

    private static void RegisterPlatformTpmCustody(IServiceCollection services, IConfiguration configuration, bool isSovereign)
    {
        var custodyDirectory = ResolveLocalCustodyDirectory(configuration);
        if (OperatingSystem.IsWindows())
        {
            RegisterWindowsTpmCustody(services, custodyDirectory, isSovereign);
        }
        else if (OperatingSystem.IsMacOS())
        {
            RegisterMacOsKeychainCustody(services);
        }
        else if (OperatingSystem.IsLinux())
        {
            RegisterLinuxCustody(services, custodyDirectory, isSovereign);
        }
    }

    private static string? ResolveLocalCustodyDirectory(IConfiguration configuration)
    {
        var home = SovereignHome.Resolve(configuration);
        return home.IsInMemory ? null : Path.Combine(home.RootPath, "custody");
    }

    private static void RegisterLinuxCustody(IServiceCollection services, string? custodyDirectory, bool isSovereign)
    {
        services.RemoveAll<IMasterKeyCustody>();
        if (DevTpmRm0Transport.IsAvailable())
        {
            services.AddSingleton<IMasterKeyCustody>(static _ => new LinuxTpm2MasterKeyCustody());
            return;
        }

        if (!isSovereign)
        {
            services.AddSingleton<IMasterKeyCustody>(_ => new LinuxUserKeyringCustody(custodyDirectory));
            return;
        }

        services.AddSingleton<IMasterKeyCustody>(static _ =>
            throw new InvalidOperationException("Linux TPM 2.0 Resource Manager (/dev/tpmrm0) is not available on this machine."));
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
            var header = PortableFido2Argon2Custody.DeserializeHeaderJson(File.ReadAllText(headerPath));
            return PortableFido2Argon2Custody.Unlock(header, passphrase, fido2Provider, enforceProductionFloor: enforceProductionFloor);
        }

        var enrolled = PortableFido2Argon2Custody.EnrollNew(passphrase, kdfOverride, fido2Provider, enforceProductionFloor: enforceProductionFloor);
        PersistHeaderIfDiskBacked(home, headerPath, enrolled);
        return enrolled;
    }

    private static void PersistHeaderIfDiskBacked(SovereignHome home, string headerPath, PortableFido2Argon2Custody enrolled)
    {
        if (home.IsInMemory)
        {
            return;
        }

        var dir = Path.GetDirectoryName(headerPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = headerPath + ".tmp";
        File.WriteAllText(tmp, enrolled.SerializeHeaderJson());
        File.Move(tmp, headerPath, overwrite: true);
    }

    public static MasterKeyCustodyKind ResolveCustodyKind(IMasterKeyCustody custody)
    {
        ArgumentNullException.ThrowIfNull(custody);
        return custody switch
        {
            IHostMasterKeyCustody hostCustody => hostCustody.Kind,
            FileMasterKeyCustody => MasterKeyCustodyKind.File,
            ConfiguredMasterKeyCustody => MasterKeyCustodyKind.Configured,
            _ => MasterKeyCustodyKind.Configured,
        };
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindowsTpmCustody(IServiceCollection services, string? custodyDirectory, bool isSovereign)
    {
        services.RemoveAll<IMasterKeyCustody>();
        if (WindowsCngTpmMasterKeyCustody.IsAvailable())
        {
            services.AddSingleton<IMasterKeyCustody>(static _ => new WindowsCngTpmMasterKeyCustody());
            return;
        }

        if (!isSovereign)
        {
            services.AddSingleton<IMasterKeyCustody>(_ => new DpapiUserMasterKeyCustody(custodyDirectory));
            return;
        }

        services.AddSingleton<IMasterKeyCustody>(static _ =>
            throw new InvalidOperationException("The Microsoft Platform Crypto Provider (TPM) is not available on this machine."));
    }

    [SupportedOSPlatform("macos")]
    private static void RegisterMacOsKeychainCustody(IServiceCollection services)
    {
        services.RemoveAll<IMasterKeyCustody>();
        services.AddSingleton<IMasterKeyCustody>(static _ => MacOsKeychainMasterKeyCustody.IsAvailable()
            ? new MacOsKeychainMasterKeyCustody()
            : throw new InvalidOperationException("Apple Security.framework Keychain custody is only available on macOS."));
    }
}
