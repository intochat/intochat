using DigitalBrain.Modules;

namespace DigitalBrain.Graph;

[Module("brain-graph")]
public sealed class GraphModule : Module
{
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}
