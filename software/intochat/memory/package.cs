using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Memory;

[SoftwarePackage("intochat", "memory", "1.0.0")]
public sealed class MemoryPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "memory"), "1.0.0")
    {
        Title = "IntoChat Memory",
        Description = "Windowed reactive memory extractor committing atomic MemoryDeltaEnvelope records and pgvector embeddings for IRelate.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IMemoryIndexer"],
        Requires = [new SoftwareId("relatedb", "relate")],
        Scripts = ["scripts/memory.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };
}
