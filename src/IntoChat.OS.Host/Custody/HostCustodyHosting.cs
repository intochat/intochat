using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.Ephemeral;
using IntoChat.OS.Host.Custody.Tpm2;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Host.Custody;

public static class HostCustodyHosting
{
    public static IServiceCollection AddHostMasterKeyCustody(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var runtimeOptions = RuntimeOptions.Resolve(services);
        var custodyRaw = configuration[runtimeOptions.CustodyConfigurationKey]
            ?? configuration[IntoChatOSNames.CustodyConfigurationKey];
        var topology = configuration[IntoChatOSNames.TopologyKey];
        var isSovereign = IntoChatOSNames.IsSovereignTopology(topology);

        MasterKeyCustodyKind? requestedKind = null;
        if (Enum.TryParse<MasterKeyCustodyKind>(custodyRaw, ignoreCase: true, out var parsedKind))
        {
            requestedKind = parsedKind;
        }
        else if (isSovereign && KernelCmdlineParser.TryParseMode(configuration[IntoChatOSNames.BootModeKey], out var bootMode))
        {
            requestedKind = bootMode switch
            {
                SovereignBootMode.Installed => MasterKeyCustodyKind.Tpm,
                SovereignBootMode.Portable => MasterKeyCustodyKind.PortableFido2,
                SovereignBootMode.Ephemeral or SovereignBootMode.Installer => MasterKeyCustodyKind.EphemeralRam,
                _ => null,
            };
        }

        if (requestedKind == MasterKeyCustodyKind.Tpm)
        {
            if (OperatingSystem.IsWindows())
            {
                RegisterWindowsTpmCustody(services);
            }
            else if (OperatingSystem.IsLinux())
            {
                services.RemoveAll<IMasterKeyCustody>();
                services.AddSingleton<IMasterKeyCustody>(static _ => DevTpmRm0Transport.IsAvailable()
                    ? new LinuxTpm2MasterKeyCustody()
                    : throw new InvalidOperationException("Linux TPM 2.0 Resource Manager (/dev/tpmrm0) is not available on this machine."));
            }
        }
        else if (requestedKind == MasterKeyCustodyKind.EphemeralRam)
        {
            services.RemoveAll<IMasterKeyCustody>();
            services.TryAddSingleton<EphemeralRamMasterKeyCustody>();
            services.AddSingleton<IMasterKeyCustody>(static sp => sp.GetRequiredService<EphemeralRamMasterKeyCustody>());
        }

        return services;
    }

    public static MasterKeyCustodyKind ResolveCustodyKind(IMasterKeyCustody custody)
    {
        ArgumentNullException.ThrowIfNull(custody);
        return custody switch
        {
            FileMasterKeyCustody => MasterKeyCustodyKind.File,
            ConfiguredMasterKeyCustody => MasterKeyCustodyKind.Configured,
            LinuxTpm2MasterKeyCustody => MasterKeyCustodyKind.Tpm,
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
}
