using System.Reflection;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Gallery;
using IntoChat.OS.Modules.UI.Controls;

namespace IntoChat.OS.Architecture.Tests.Unit;

// The UI Gallery shows every kind the showcase catalog lists: a control neuron kind as a slotted child, a data node kind from its examples.
public sealed class GalleryCatalogFacts
{
    [Fact]
    public void Lists_every_catalog_kind()
    {
        using var catalog = JsonDocument.Parse(NodeSchema.GenerateCatalog());
        foreach (var entry in catalog.RootElement.EnumerateArray())
        {
            var kind = entry.GetProperty("kind").GetString()!;
            var isNeuron = entry.GetProperty("isNeuron").GetBoolean();
            var page = GalleryPages.Find(kind, isNeuron);
            Assert.True(page is not null, $"The UI Gallery has no page for '{kind}'.");
            Assert.Equal(isNeuron ? GalleryPages.ControlNeuron : GalleryPages.DataNode, page.Group);
        }
    }

    // The Gallery names its kinds in a typed registry (no assembly scan at run time); reflection here proves the registry is whole.
    [Fact]
    public void Registry_names_every_control_contract_and_every_view_node_exactly_once()
    {
        string[] contracts = [.. typeof(ICheckBoxControl).Assembly.GetExportedTypes()
            .Where(type => type.Namespace == typeof(ICheckBoxControl).Namespace)
            .Select(type => type.GetCustomAttribute<DefaultNeuronTypeAttribute>()?.Type)
            .OfType<string>()
            .Where(type => type.StartsWith("control.", StringComparison.Ordinal))
            .Select(type => type["control.".Length..])
            .Order(StringComparer.Ordinal)];
        Assert.Equal(contracts, GalleryPages.NeuronKinds.Order(StringComparer.Ordinal));

        var nodes = ViewNodeAttribute.DiscoverAll();
        Assert.Equal(nodes.Count, GalleryPages.NodeKinds.Count);
        foreach (var node in GalleryPages.NodeKinds) { Assert.Equal(nodes[node.Kind], node.Type); }
        Assert.Equal(GalleryPages.All.Count, GalleryPages.All.Select(page => page.Id).Distinct(StringComparer.Ordinal).Count());
    }

    // Every [Showcase] example a registered node type declares comes back as a node of that kind.
    [Fact]
    public void Every_registered_node_reads_its_showcase_examples()
    {
        foreach (var node in GalleryPages.NodeKinds)
        {
            var declared = node.Type.GetConstructors().SelectMany(ctor => ctor.GetParameters()).SelectMany(parameter => parameter.GetCustomAttributes<ShowcaseAttribute>())
                .Concat(node.Type.GetProperties().SelectMany(property => property.GetCustomAttributes<ShowcaseAttribute>()))
                .Select(showcase => showcase.ExampleJson).Distinct(StringComparer.Ordinal).Count();
            Assert.Equal(declared, GalleryPages.Examples(node.Kind).Count);
        }
    }
}
