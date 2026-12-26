using IntoChat.Host.Configuration;
using IntoChat.Host.Strategies;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;

namespace IntoChat.Kernel;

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

        _ = builder.Services.AddSingleton(home);
        _ = builder.Services.AddSingleton(profile);
        return profile;
    }

    private static void ApplyBootManifest(WebApplicationBuilder builder, string manifestPath)
    {
        var manifest = KernelBootManifest.ReadAndZeroize(manifestPath);
        _ = builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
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
            ["IntoChatOS:Custody:PortablePassphrase"] = manifest.PortablePassphrase,
        });

        if (string.IsNullOrWhiteSpace(manifest.SocketPath) || manifest.AllowLanMobile)
        {
            _ = builder.WebHost.UseUrls(manifest.BindUrl);
        }
    }
}
