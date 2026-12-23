using IntoChat.Testing;

namespace IntoChat.Modules.Mcp.Tests.Integration;

// Integration tier: the module's plain neurons on TestOS and on SiloHost.Local (06-06d).
public sealed class McpFixture : BothRuntimesFixture
{
    public static TheoryData<NeuronRuntimeKind> Kinds => NeuronRuntimeKinds.Both;

    protected override IReadOnlyList<Type> Modules { get; } = [typeof(IntoChat.Provisioning.ProvisioningModule)];

    // The neuron's [Signal] records live in the contracts assembly.
}
