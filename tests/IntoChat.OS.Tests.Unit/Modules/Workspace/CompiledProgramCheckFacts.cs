using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Host.Kernel;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Modules.Apps.Tests.Unit;

// The compiled-program check on an app record: a copy the host shipped and loaded passes on provenance (its stored type name may be
// stale after the type moved); every other record passes only when its stored type name resolves, as before.
public sealed class CompiledProgramCheckFacts
{
    private const string Stale = "IntoChat.OS.Apps.Gone.GoneApp, IntoChat.OS.Apps";
    private static readonly BrainId Owner = new("owner");

    private static FeatureCatalog Catalog()
        => new([typeof(AppsModule).Assembly, typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly, typeof(IntoChat.CreativeStudio.CreativeStudioModule).Assembly]);

    private static TestOS Os(bool hosted)
    {
        var services = new ServiceCollection();
        services.AddOptions<AppsOptions>();
        services.AddSingleton(TimeProvider.System);
        if (hosted) { services.AddSingleton<IHostedAppTypes>(new CatalogHostedAppTypes(Catalog())); }
        return TestOS.Local(o => o.Services = services.BuildServiceProvider()).Register<AppNeuron>();
    }

    private static IDisposable Person()
        => IntoChat.OS.Tests.TestEdge.Authority.Enter(IntoChat.OS.Tests.TestEdge.Authority.Person("owner", "owner", Owner));

    private static NeuronId IdOf(string name)
        => new(Owner, IntoChat.OS.Host.Primitives.AppGrainType.Name, IntoChat.OS.Host.Primitives.AppRef.Of(Owner, name).Key);

    private static AppOrigin Shipped(string name, string version) => new(ShippedApps.Publisher, new AppSource.Shipped(), name, version);

    private static AppBundle InoWith(string? compiledType)
        => new("ino", "1.0.0", new AppManifest("Ino", "Talk", [], [], []), "", [], compiledType);

    private static async Task<AppSnapshot> Restored(TestOS os, NeuronId id)
    {
        await os.Deactivate(id);
        var app = os.Get<IApp>(id);
        _ = await app.Read();
        await os.Idle();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await os.Idle();
        return await app.Read();
    }

    [Fact]
    public async Task CompiledProgramCheck_EnforcesHostProvenanceStaleTypeRefusalsAndShippedBundles()
    {
        using var person = Person();

        // Hosted = true: shipped loaded app restores with stale type without rewriting settings, while non-loaded/untrusted/edited fail
        await using (var os = Os(hosted: true))
        {
            var inoId = IdOf("ino");
            var ino = os.Get<IApp>(inoId);
            var imported = await ino.Import(InoWith(Stale), Shipped("ino", "1.0.0"));
            Assert.Equal(AppStatus.Live, imported.Status);
            var configured = await ino.Configure([], []);
            var restored = await Restored(os, inoId);
            Assert.Equal((Stale, Stale), (configured.Settings[AppTrust.CompiledTypeSetting], restored.Settings[AppTrust.CompiledTypeSetting]));
            Assert.DoesNotContain(restored.Activity, line => line.StartsWith("restore failed:", StringComparison.Ordinal));

            var notesBundle = new AppBundle("notes", "1.0.0", new AppManifest("Notes", "Keep notes", [], [], []), "", [], Stale);
            await Assert.ThrowsAsync<InvalidOperationException>(() => os.Get<IApp>(IdOf("notes")).Import(notesBundle, Shipped("notes", "1.0.0")));
        }

        foreach (var (origin, expectedFail) in new (AppOrigin?, bool)[]
        {
            (null, true),
            (new AppOrigin("someone-else", new AppSource.Shipped(), "ino", "1.0.0"), true),
            (Shipped("settings", "1.0.0"), true),
        })
        {
            await using var os = Os(hosted: true);
            await Assert.ThrowsAsync<InvalidOperationException>(() => os.Get<IApp>(IdOf("ino")).Import(InoWith(Stale), origin));
        }

        // Edited shipped copy fails on stale replace
        await using (var os = Os(hosted: true))
        {
            var app = os.Get<IApp>(IdOf("ino"));
            await app.Import(InoWith(typeof(ChatWorkspaceNeuron).AssemblyQualifiedName), Shipped("ino", "1.0.0"));
            await app.Rollback("1.0.0");
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.Replace(InoWith(Stale) with { Version = "1.2.0" }));
        }

        // Hosted = false: resolvable passes, stale fails
        await using (var os = Os(hosted: false))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => os.Get<IApp>(IdOf("ino")).Import(InoWith(Stale), Shipped("ino", "1.0.0")));
        }
        await using (var os = Os(hosted: false))
        {
            Assert.Equal(AppStatus.Live, (await os.Get<IApp>(IdOf("ino")).Import(InoWith(typeof(ChatWorkspaceNeuron).AssemblyQualifiedName))).Status);
        }

        // Both hosted modes accept plain bundles, dynamic bundles, and all compiled apps
        foreach (var hosted in new[] { true, false })
        {
            await using var os = Os(hosted);
            var plain = await os.Get<IApp>(IdOf("plain-notes")).Import(new AppBundle("plain-notes", "1.0.0", new AppManifest("Notes", "Keep notes", [], [], []), "", []));
            Assert.Equal(AppStatus.Live, plain.Status);
            Assert.False(plain.Settings.ContainsKey(AppTrust.CompiledTypeSetting));

            var compiled = CompiledApps.Of(typeof(IntoChat.OS.Apps.Settings.SettingsApp).Assembly)
                .Concat(CompiledApps.Of(typeof(AppsModule).Assembly))
                .Select(a => a.Bundle)
                .Append(IntoChat.CreativeStudio.Screens.CreativeStudioApp.Bundle)
                .Where(b => !string.IsNullOrWhiteSpace(b.CompiledType))
                .DistinctBy(b => b.Name, StringComparer.Ordinal);
            foreach (var bundle in compiled)
            {
                Assert.Equal(AppStatus.Live, (await os.Get<IApp>(IdOf(bundle.Name)).Import(bundle, Shipped(bundle.Name, bundle.Version))).Status);
            }
        }
    }
}
