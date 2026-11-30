using DigitalBrain.Modules;

namespace DigitalBrain.Graph;

/// <summary>An empty module that hosts no neuron. It stays only while a host still names it, and is removed once none does.</summary>
[Module("brain-graph")]
public sealed class GraphModule : Module
{
    /// <summary>What this module provides, requires and needs: nothing.</summary>
    public static ModuleManifest Manifest { get; } = new([], [], [], [], []);
}
