using Xunit;

namespace DigitalBrain.Testing;

public enum NeuronRuntimeKind
{
    TestOS,
    Silo,
}

public static class NeuronRuntimeKinds
{
    public static TheoryData<NeuronRuntimeKind> Both => new(NeuronRuntimeKind.TestOS, NeuronRuntimeKind.Silo);
}
