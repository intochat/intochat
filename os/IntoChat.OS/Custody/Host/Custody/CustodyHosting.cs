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

        services.RemoveAll<IMasterKeyCustody>();
        services.TryAddSingleton<IRootKeyStore>(sp => ResolveRootKeyStore(configuration, sp.GetRequiredService<SovereignHome>()));
        services.AddSingleton<IMasterKeyCustody>(sp => KeepsRootKeyInMemory(configuration, sp.GetRequiredService<SovereignHome>())
            ? new EphemeralRamMasterKeyCustody()
            : new MasterKeyCustody(sp.GetRequiredService<IRootKeyStore>()));
        return services;
    }

    // The RAM root of an amnesic home can be a folder under the shared temporary folder, where another user
    // could read the key or plant one. So the key never leaves the process, unless a person set one.
    private static bool KeepsRootKeyInMemory(IConfiguration configuration, SovereignHome home)
        => (Enum.TryParse<MasterKeyCustodyKind>(configuration[IntoChatOSNames.CustodyConfigurationKey], ignoreCase: true, out var kind)
                && kind == MasterKeyCustodyKind.EphemeralRam)
            || (home.DefaultCustodyKind == MasterKeyCustodyKind.EphemeralRam
                && string.IsNullOrWhiteSpace(configuration[IntoChatOSNames.MasterKeyConfigurationKey]));

    internal static IRootKeyStore ResolveRootKeyStore(IConfiguration configuration, SovereignHome home)
    {
        var configuredMasterKey = configuration[IntoChatOSNames.MasterKeyConfigurationKey];
        if (!string.IsNullOrWhiteSpace(configuredMasterKey))
        {
            return new ConfiguredRootKeyStore(configuredMasterKey);
        }

        var custodyDir = Path.Combine(home.RootPath, "custody");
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
