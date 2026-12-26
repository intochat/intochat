using IntoChat.Host.Configuration;
using IntoChat.Host.Custody.Ephemeral;
using IntoChat.Host.Strategies;
using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Custody;

public static class CustodyHosting
{
    public static IServiceCollection AddIntoChatCustody(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var custodyRaw = configuration[IntoChatOSNames.CustodyConfigurationKey];
        if (Enum.TryParse<MasterKeyCustodyKind>(custodyRaw, ignoreCase: true, out var kind)
            && kind == MasterKeyCustodyKind.EphemeralRam)
        {
            services.RemoveAll<IMasterKeyCustody>();
            services.TryAddSingleton<EphemeralRamMasterKeyCustody>();
            services.AddSingleton<IMasterKeyCustody>(static sp => sp.GetRequiredService<EphemeralRamMasterKeyCustody>());
            return services;
        }

        services.RemoveAll<IMasterKeyCustody>();
        services.TryAddSingleton<IRootKeyStore>(_ => ResolveRootKeyStore(configuration));
        services.AddSingleton<IMasterKeyCustody, MasterKeyCustody>();
        return services;
    }

    private static IRootKeyStore ResolveRootKeyStore(IConfiguration configuration)
    {
        var configuredMasterKey = configuration[IntoChatOSNames.MasterKeyConfigurationKey];
        if (!string.IsNullOrWhiteSpace(configuredMasterKey))
        {
            return new ConfiguredRootKeyStore(configuredMasterKey);
        }

        var home = SovereignHome.Resolve(configuration);
        var custodyDir = home.IsInMemory ? null : Path.Combine(home.RootPath, "custody");

        if (OperatingSystem.IsWindows())
        {
            return new DpapiRootKeyStore(custodyDir);
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacOsKeychainRootKeyStore();
        }

        return new FileRootKeyStore(custodyDir);
    }
}
