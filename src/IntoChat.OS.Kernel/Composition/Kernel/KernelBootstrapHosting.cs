using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Strategies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Kernel.Composition.Kernel;

internal static class KernelBootstrapHosting
{
    public static IBootstrapStrategy SelectBootstrapStrategy(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var manifestArg = args.FirstOrDefault(static a => a.StartsWith("--manifest=", StringComparison.OrdinalIgnoreCase));

        if (manifestArg is not null)
        {
            var manifestPath = manifestArg["--manifest=".Length..];
            return new StandardHostBootstrapStrategy(builder => ApplyBootManifest(builder, manifestPath));
        }

        return new StandardHostBootstrapStrategy();
    }

    public static EnvironmentProfile RegisterEnvironmentProfile(this WebApplicationBuilder builder, IBootstrapStrategy bootstrap)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(bootstrap);

        bootstrap.ConfigureBuilder(builder);
        var home = SovereignHome.Resolve(builder.Configuration);
        var profile = new EnvironmentProfile(
            Name: $"{bootstrap.Name}:{home.Mode}",
            Home: home,
            Bootstrap: bootstrap);

        builder.Services.AddSingleton(home);
        builder.Services.AddSingleton(profile);
        return profile;
    }

    private static void ApplyBootManifest(WebApplicationBuilder builder, string manifestPath)
    {
        var manifest = KernelBootManifest.ReadAndZeroize(manifestPath);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [IntoChatOSNames.HomeKey] = manifest.HomeDirectory,
            [IntoChatOSNames.MasterKeyConfigurationKey] = manifest.MasterKey,
            ["IntoChatOS:Security:PresenceTokenFile"] = manifest.PresenceTokenFile,
            ["IntoChatOS:Security:PresenceTokenHash"] = manifest.PresenceTokenHash,
            ["IntoChatOS:Auth:Posture"] = manifest.AuthPosture,
            [IntoChatOSNames.TopologyKey] = string.IsNullOrWhiteSpace(manifest.SocketPath)
                ? IntoChatOSNames.TopologyLocal
                : (builder.Configuration[IntoChatOSNames.TopologyKey] ?? IntoChatOSNames.TopologyLocal),
            [IntoChatOSNames.BindKey] = manifest.AllowLanMobile ? "0.0.0.0" : null,
            [IntoChatOSNames.SocketPathKey] = manifest.SocketPath,
            [IntoChat.OS.Host.Custody.HostCustodyHosting.PortablePassphraseConfigurationKey] = manifest.PortablePassphrase,
        });

        if (string.IsNullOrWhiteSpace(manifest.SocketPath) || manifest.AllowLanMobile)
        {
            builder.WebHost.UseUrls(manifest.BindUrl);
        }
    }
}
