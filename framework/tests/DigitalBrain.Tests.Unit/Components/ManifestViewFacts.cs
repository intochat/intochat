using DigitalBrain.Capabilities;
using DigitalBrain.Components;
using DigitalBrain.Modules;
using DigitalBrain.Units;

namespace DigitalBrain.Tests.Unit.Components;

public sealed class ManifestViewFacts
{
    [Fact]
    public void ModuleManifest_From_projects_id_and_provides()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("module.orders"),
            Kind: ComponentKind.Module,
            Provides: [typeof(ITestOrdersCapability), typeof(IPlainHelperContract)]);

        var manifest = ModuleManifest.From(component);

        Assert.Equal("orders", manifest.Id);
        Assert.Equal([new CapabilityId("orders", 1)], manifest.Provides);
        Assert.Empty(manifest.Requires);
        Assert.Empty(manifest.Needs);
        Assert.Empty(manifest.Settings);
        Assert.Empty(manifest.Secrets);
    }

    [Fact]
    public void ModuleManifest_From_keeps_id_without_module_prefix()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("custom.id"),
            Kind: ComponentKind.Module);

        var manifest = ModuleManifest.From(component);

        Assert.Equal("custom.id", manifest.Id);
    }

    [Fact]
    public void SynapseNeeds_From_projects_alias_reactions_and_view()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("unit.digest"),
            Face: new ComponentFace("Digest", "Daily summary"),
            Kind: ComponentKind.Unit,
            Reacts: [typeof(TestOrderPlacedSignal), typeof(UnmarkedSignal)]);

        var needs = SynapseNeeds.From(component);

        Assert.Equal("digest", needs.Alias);
        Assert.Equal(["orders.placed", nameof(UnmarkedSignal)], needs.Reactions);
        Assert.Empty(needs.Schedules);
        Assert.True(needs.HasView);
    }

    [Fact]
    public void SynapseNeeds_From_sets_HasView_false_when_face_is_null()
    {
        var component = new ComponentManifest(
            Id: new ComponentId("plain-unit"),
            Kind: ComponentKind.Unit);

        var needs = SynapseNeeds.From(component);

        Assert.Equal("plain-unit", needs.Alias);
        Assert.False(needs.HasView);
        Assert.Empty(needs.Reactions);
    }

    [Capability("orders", 1)]
    private interface ITestOrdersCapability;

    private interface IPlainHelperContract;

    [Signal("orders.placed")]
    private sealed record TestOrderPlacedSignal;

    private sealed record UnmarkedSignal;
}
