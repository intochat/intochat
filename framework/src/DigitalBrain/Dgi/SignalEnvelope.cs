using DigitalBrain.Information;

namespace DigitalBrain.Dgi;

public enum AuthorityRing : byte
{
    KernelFrozen = 0,
    OwnerTrusted = 1,
    ImportedPack = 2,
}

public enum SynapsePolarity : byte
{
    Excitatory = 0,
    Inhibitory = 1,
    HardVeto = 2,
}

public enum PlasticityMode : byte
{
    Frozen = 0,
    ThreeFactorVerified = 1,
}

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EphemeralSignalAttribute : Attribute;

public sealed record SignalEnvelope(
    string SignalId,
    string TraceId,
    string? ParentSignalId,
    long HlcTick,
    NeuronId Publisher,
    AuthorityRing Ring,
    Signal Payload,
    InformationSpan? Information = null,
    ReadOnlyMemory<float> SemanticGauge384 = default,
    float Valence = 0f,
    bool EndOfStream = true)
{
    public bool IsVerificationFeedback => MathF.Abs(Valence) > 1e-5f;

    public bool IsEphemeral => Attribute.IsDefined(Payload.GetType(), typeof(EphemeralSignalAttribute));
}

public sealed record StimulusOptions(
    string? TraceId = null,
    string? ParentSignalId = null,
    NeuronId? Publisher = null,
    AuthorityRing Ring = AuthorityRing.OwnerTrusted,
    InformationSpan? Information = null,
    ReadOnlyMemory<float> SemanticGauge384 = default,
    float Valence = 0f,
    int MaxWaveDepth = 6,
    int TopKFrontier = 12);
