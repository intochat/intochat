using DigitalBrain.Information;
using DigitalBrain.Vectors;

namespace DigitalBrain;

public abstract record Signal;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EphemeralSignalAttribute : Attribute;

public readonly record struct HybridLogicalTimestamp(long WallClockUtcTicks, uint LogicalCounter)
    : IComparable<HybridLogicalTimestamp>
{
    public static bool operator <(HybridLogicalTimestamp left, HybridLogicalTimestamp right) => left.CompareTo(right) < 0;
    public static bool operator <=(HybridLogicalTimestamp left, HybridLogicalTimestamp right) => left.CompareTo(right) <= 0;
    public static bool operator >(HybridLogicalTimestamp left, HybridLogicalTimestamp right) => left.CompareTo(right) > 0;
    public static bool operator >=(HybridLogicalTimestamp left, HybridLogicalTimestamp right) => left.CompareTo(right) >= 0;

    public int CompareTo(HybridLogicalTimestamp other)
    {
        var wallCompare = WallClockUtcTicks.CompareTo(other.WallClockUtcTicks);
        return wallCompare != 0 ? wallCompare : LogicalCounter.CompareTo(other.LogicalCounter);
    }
}

public sealed class HybridLogicalClock(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private long _lastWallTicks;
    private uint _logicalCounter;

    public HybridLogicalTimestamp AdvanceLocal()
    {
        lock (_gate)
        {
            var nowTicks = _timeProvider.GetUtcNow().UtcTicks;
            if (nowTicks > _lastWallTicks)
            {
                _lastWallTicks = nowTicks;
                _logicalCounter = 0;
            }
            else
            {
                _logicalCounter++;
            }

            return new HybridLogicalTimestamp(_lastWallTicks, _logicalCounter);
        }
    }

    public HybridLogicalTimestamp ObserveRemote(HybridLogicalTimestamp remote)
    {
        lock (_gate)
        {
            var nowTicks = _timeProvider.GetUtcNow().UtcTicks;
            var maxWall = Math.Max(nowTicks, Math.Max(_lastWallTicks, remote.WallClockUtcTicks));
            if (maxWall == _lastWallTicks && maxWall == remote.WallClockUtcTicks)
            {
                _logicalCounter = Math.Max(_logicalCounter, remote.LogicalCounter) + 1;
            }
            else if (maxWall == _lastWallTicks)
            {
                _logicalCounter++;
            }
            else if (maxWall == remote.WallClockUtcTicks)
            {
                _logicalCounter = remote.LogicalCounter + 1;
            }
            else
            {
                _logicalCounter = 0;
            }

            _lastWallTicks = maxWall;
            return new HybridLogicalTimestamp(_lastWallTicks, _logicalCounter);
        }
    }
}

public readonly record struct OutcomeValence
{
    public static OutcomeValence Neutral { get; } = new(0f);
    public static OutcomeValence VerifiedSuccess { get; } = new(1f);
    public static OutcomeValence FalsifiedFailure { get; } = new(-1f);

    public OutcomeValence(float value)
    {
        Value = Math.Clamp(value, -1f, 1f);
    }

    public float Value { get; }

    public bool HasVerificationFeedback => MathF.Abs(Value) > 1e-5f;
}

public sealed record SignalEnvelope(
    SignalId Id,
    CausalTraceId TraceId,
    SignalId? ParentId,
    HybridLogicalTimestamp Timestamp,
    NeuronId Publisher,
    AuthorityRing Ring,
    Signal Payload,
    ContentSlice? AttachedContent = null,
    SemanticVector? MeaningVector = null,
    OutcomeValence Valence = default)
{
    public SignalTypeId SignalType => SignalTypeId.FromSignalType(Payload.GetType());

    public bool IsEphemeral => Attribute.IsDefined(Payload.GetType(), typeof(EphemeralSignalAttribute));
}

public sealed record StimulusContext(
    CausalTraceId? TraceId = null,
    SignalId? ParentId = null,
    NeuronId? Publisher = null,
    AuthorityRing Ring = AuthorityRing.Owner,
    ContentSlice? AttachedContent = null,
    SemanticVector? MeaningVector = null,
    OutcomeValence Valence = default,
    int MaxPropagationHops = 6,
    int MaxActiveFrontierWidth = 12);

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.neuron-mounted@1")]
public sealed record NeuronMounted(NeuronId NeuronId, IReadOnlyList<CapabilityId> Capabilities) : Signal;

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.neuron-unmounted@1")]
public sealed record NeuronUnmounted(NeuronId NeuronId) : Signal;

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.knowledge-pack-mounted@1")]
public sealed record KnowledgePackMounted(KnowledgePackId PackId, AuthorityRing Ring, int SynapseCount) : Signal;

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.knowledge-pack-unmounted@1")]
public sealed record KnowledgePackUnmounted(KnowledgePackId PackId, int RemovedSynapseCount) : Signal;

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.synapse-veto-triggered@1")]
public sealed record SynapseVetoTriggered(
    SynapseId GuardSynapseId,
    AuthorityRing GuardRing,
    NeuronId BlockedNeuronId,
    CausalTraceId TraceId,
    string Reason) : Signal;

[EphemeralSignal]
[SignalContract("digitalbrain.kernel.synapse-weight-refined@1")]
public sealed record SynapseWeightRefined(
    SynapseId SynapseId,
    CausalTraceId TraceId,
    SynapseWeight PreviousWeight,
    SynapseWeight UpdatedWeight) : Signal;
