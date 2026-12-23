using DigitalBrain.Engine;

namespace IntoChat.Software.IntoChat.Memory;

[SoftwarePackage("intochat", "memory", "1.0.0")]
public sealed class MemoryPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "memory"), "1.0.0")
    {
        Title = "IntoChat Memory",
        Description = "Windowed reactive memory extractor committing atomic MemoryDeltaEnvelope records and vector embeddings.",
        Category = global::IntoChat.Sdk.Wire.SoftwareCategory.System,
        Delivery = global::IntoChat.Sdk.Wire.SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        RequiredCapabilities = ["storage.state", "storage.graph"],
        Requires = [new SoftwareId("relatedb", "relate")],
        Scripts = ["scripts/memory.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };

    public static void Mount(ISoftwareContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var memory = new NeuronId(context.BrainId, "memory.window", "main");
        _ = context.Neuron(brainId => new WindowedMemoryNeuron(new NeuronId(brainId, "memory.window", "main")))
            .Synapse(WeightedSynapse.Pin<UtteranceObserved>(new SynapseId("memory.utterance"), NeuronTarget.All, memory))
            .Synapse(WeightedSynapse.Pin<MemoryWindowFlushRequested>(new SynapseId("memory.flush"), NeuronTarget.All, memory));
    }
}
