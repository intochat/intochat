using System.Reflection;
using DigitalBrain.Modules.Options;
using Orleans;
using IntoChat.OS.Host.Configuration;

namespace IntoChat.OS.Architecture.Tests.Unit;

public sealed class StorageRingFacts
{
    private static readonly Assembly Apps = Assembly.Load("IntoChat.OS.Core");

    private static bool IsPlatformGrain(Type type)
        => (type.FullName?.StartsWith("IntoChat.OS.Modules.Identity.", StringComparison.Ordinal) ?? false)
            || type.FullName is "IntoChat.OS.Modules.Apps.MarketplaceGrain";

    // Brain state and platform authority remain separate storage boundaries in one runtime. Every context now lives in
    // the one IntoChat.OS.Core assembly, so the platform boundary is the Identity namespace (plus the marketplace grain).
    [Fact]
    public void NeuronsPersistInClusterStorageAndPlatformGrainsInPlatformStorage()
    {
        var sites = new[] { typeof(DigitalBrain.Modules.Options.ModuleId).Assembly, Apps }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false })
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .SelectMany(constructor => constructor.GetParameters())
                .Select(parameter => (type, storage: parameter.GetCustomAttribute<PersistentStateAttribute>()?.StorageName)))
            .Where(site => site.storage is not null)
            .ToArray();
        var offenders = sites
            .Where(site => IsPlatformGrain(site.type) ? site.storage != IntoChatOSNames.PlatformGrainStorage : site.storage != IntoChatOSNames.ClusterGrainStorage)
            .Select(site => $"{site.type.FullName} -> {site.storage}")
            .ToArray();

        Assert.True(offenders.Length == 0, string.Join(Environment.NewLine, offenders));
        Assert.Contains(sites, site => IsPlatformGrain(site.type));
    }
}
