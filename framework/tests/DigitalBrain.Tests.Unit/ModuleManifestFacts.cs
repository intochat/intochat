using DigitalBrain.Modules;
using DigitalBrain.Capabilities;

namespace DigitalBrain.Tests.Unit;

public sealed class SampleOptions
{
    public string? Value { get; set; }
}

[Module("sample.module")]
public sealed class SampleModule : Module
{
    public static ModuleManifest Manifest { get; } = new(
        Provides: [CapabilityId.Parse("storage@1")],
        Requires: [],
        Needs: [Need.State("drive"), Need.Http],
        Settings: [Setting.Of<SampleOptions>()],
        Secrets: [Secret.Named("google-oauth")]);
}

public sealed class UnmarkedModule : Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}

[Module("dup.provides")]
public sealed class DuplicateProvidesModule : Module
{
    public static ModuleManifest Manifest { get; } = new([Capability.Storage.V1, Capability.Storage.V1], [], [], [], []);
}

[Module("dup.requires")]
public sealed class DuplicateRequiresModule : Module
{
    public static ModuleManifest Manifest { get; } = new([], [Capability.Secrets.V1, CapabilityId.Parse("secrets@1")], [], [], []);
}

[Module("no.manifest")]
public sealed class ManifestlessModule : Module;

public sealed class ModuleManifestFacts
{
    [Fact]
    public void ManifestReflectionSettingsSecretsDuplicatesAndRetiredNouns()
    {
        var manifest = ModuleManifest.Of(typeof(SampleModule));
        Assert.Equal("sample.module", manifest.Id);
        Assert.Equal([new CapabilityId("storage", 1)], manifest.Provides);
        Assert.Equal([Need.State("drive"), Need.Http], manifest.Needs);
        Assert.Equal("google-oauth", Assert.Single(manifest.Secrets).Name);

        var unmarked = Assert.Throws<InvalidOperationException>(() => ModuleManifest.Of(typeof(UnmarkedModule)));
        Assert.Contains(nameof(UnmarkedModule), unmarked.Message, StringComparison.Ordinal);
        Assert.Contains("[Module", unmarked.Message, StringComparison.Ordinal);

        var manifestless = Assert.Throws<InvalidOperationException>(() => ModuleManifest.Of(typeof(ManifestlessModule)));
        Assert.Contains(nameof(ManifestlessModule), manifestless.Message, StringComparison.Ordinal);
        Assert.Contains("Manifest", manifestless.Message, StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => ModuleManifest.Of(typeof(SampleOptions)));

        var setting = Setting.Of<SampleOptions>();
        Assert.Equal(typeof(SampleOptions), setting.OptionsType);
        Assert.Equal("Sample", setting.Section);
        Assert.Equal("Custom", Setting.Of<SampleOptions>("Custom").Section);

        foreach (var bad in new[] { "Google", "../x", "" })
        {
            Assert.ThrowsAny<ArgumentException>(() => Secret.Named(bad));
        }
        Assert.Equal("google-oauth", Secret.Named("google-oauth").Name);

        foreach (var (module, id, capability) in new[]
        {
            (typeof(DuplicateProvidesModule), "dup.provides", "storage@1"),
            (typeof(DuplicateRequiresModule), "dup.requires", "secrets@1"),
        })
        {
            var dupError = Assert.Throws<InvalidDataException>(() => ModuleManifest.Of(module));
            Assert.Contains(id, dupError.Message, StringComparison.Ordinal);
            Assert.Contains(capability, dupError.Message, StringComparison.Ordinal);
        }

        var names = typeof(Signal).Assembly.GetTypes()
            .Where(type => !(type.Namespace?.StartsWith("DigitalBrain.Capabilities.Connections", StringComparison.Ordinal) ?? false))
            .Select(type => type.FullName!)
            .ToList();
        Assert.DoesNotContain(names, name => name.Contains("Connector", StringComparison.OrdinalIgnoreCase));
    }
}
