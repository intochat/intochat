using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Secrets;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Serialization;

[GenerateSerializer, Alias("brain.trace")]
internal struct TraceSurrogate
{
    [Id(0)] public string TraceId;
    [Id(1)] public string PayerAccountId;
    [Id(2)] public string BrainId;
    [Id(3)] public NeuronId Origin;
    [Id(4)] public long? BudgetMicros;
}

[RegisterConverter]
internal sealed class TraceSurrogateConverter : IConverter<Trace, TraceSurrogate>
{
    public Trace ConvertFromSurrogate(in TraceSurrogate surrogate) => new()
    {
        TraceId = surrogate.TraceId,
        PayerAccountId = surrogate.PayerAccountId,
        BrainId = surrogate.BrainId,
        Origin = surrogate.Origin,
        BudgetMicros = surrogate.BudgetMicros,
    };

    public TraceSurrogate ConvertToSurrogate(in Trace value) => new()
    {
        TraceId = value.TraceId,
        PayerAccountId = value.PayerAccountId,
        BrainId = value.BrainId,
        Origin = value.Origin,
        BudgetMicros = value.BudgetMicros,
    };
}

[GenerateSerializer, Alias("brain.owner")]
internal struct OwnerSurrogate
{
    [Id(0)] public string AccountId;
}

[RegisterConverter]
internal sealed class OwnerSurrogateConverter : IConverter<Owner, OwnerSurrogate>
{
    public Owner ConvertFromSurrogate(in OwnerSurrogate surrogate) => new(surrogate.AccountId);
    public OwnerSurrogate ConvertToSurrogate(in Owner value) => new() { AccountId = value.AccountId };
}

[GenerateSerializer, Alias("brain.residency")]
internal struct BrainResidencySurrogate
{
    [Id(0)] public bool IsEphemeral;
    [Id(1)] public int MaxMemoryBytes;
    [Id(2)] public TimeSpan IdleTtl;
    [Id(3)] public int MaxTrialTurns;
    [Id(4)] public string? OwnerPrincipalId;
}

[RegisterConverter]
internal sealed class BrainResidencySurrogateConverter : IConverter<BrainResidency, BrainResidencySurrogate>
{
    public BrainResidency ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => surrogate.IsEphemeral
            ? new BrainResidency.Ephemeral(
                surrogate.MaxMemoryBytes > 0 ? surrogate.MaxMemoryBytes : BrainResidency.Ephemeral.DefaultMaxMemoryBytes,
                surrogate.IdleTtl,
                surrogate.MaxTrialTurns)
            : string.IsNullOrWhiteSpace(surrogate.OwnerPrincipalId)
                ? null!
                : new BrainResidency.Persistent(surrogate.OwnerPrincipalId);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency value) => value switch
    {
        null => default,
        BrainResidency.Ephemeral ephemeral => new()
        {
            IsEphemeral = true,
            MaxMemoryBytes = ephemeral.MaxMemoryBytes,
            IdleTtl = ephemeral.IdleTtl,
            MaxTrialTurns = ephemeral.MaxTrialTurns,
        },
        BrainResidency.Persistent persistent => new()
        {
            IsEphemeral = false,
            OwnerPrincipalId = persistent.OwnerPrincipalId,
        },
        _ => throw new InvalidOperationException($"Unknown residency type {value.GetType().Name}."),
    };
}

[RegisterConverter]
internal sealed class EphemeralBrainResidencySurrogateConverter : IConverter<BrainResidency.Ephemeral, BrainResidencySurrogate>
{
    public BrainResidency.Ephemeral ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => !surrogate.IsEphemeral && surrogate.MaxMemoryBytes <= 0
            ? null!
            : new(
                surrogate.MaxMemoryBytes > 0 ? surrogate.MaxMemoryBytes : BrainResidency.Ephemeral.DefaultMaxMemoryBytes,
                surrogate.IdleTtl,
                surrogate.MaxTrialTurns);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency.Ephemeral value)
        => value is null
            ? default
            : new()
            {
                IsEphemeral = true,
                MaxMemoryBytes = value.MaxMemoryBytes,
                IdleTtl = value.IdleTtl,
                MaxTrialTurns = value.MaxTrialTurns,
            };
}

[RegisterConverter]
internal sealed class PersistentBrainResidencySurrogateConverter : IConverter<BrainResidency.Persistent, BrainResidencySurrogate>
{
    public BrainResidency.Persistent ConvertFromSurrogate(in BrainResidencySurrogate surrogate)
        => string.IsNullOrWhiteSpace(surrogate.OwnerPrincipalId)
            ? null!
            : new(surrogate.OwnerPrincipalId);

    public BrainResidencySurrogate ConvertToSurrogate(in BrainResidency.Persistent value)
        => value is null
            ? default
            : new()
            {
                IsEphemeral = false,
                OwnerPrincipalId = value.OwnerPrincipalId,
            };
}

[GenerateSerializer, Alias("brain.state")]
internal struct BrainStateSurrogate
{
    [Id(0)] public Owner Owner;
    [Id(1)] public DateTimeOffset CreatedAt;
    [Id(2)] public BrainResidency? Residency;
}

[RegisterConverter]
internal sealed class BrainStateSurrogateConverter : IConverter<BrainState, BrainStateSurrogate>
{
    public BrainState ConvertFromSurrogate(in BrainStateSurrogate surrogate) => new(surrogate.Owner, surrogate.CreatedAt)
    {
        Residency = surrogate.Residency,
    };

    public BrainStateSurrogate ConvertToSurrogate(in BrainState value) => new()
    {
        Owner = value.Owner,
        CreatedAt = value.CreatedAt,
        Residency = value.Residency,
    };
}

[GenerateSerializer, Alias("sealed-secret")]
internal struct SealedSecretSurrogate
{
    [Id(0)] public string Cipher;
    [Id(1)] public string KeyId;
}

[RegisterConverter]
internal sealed class SealedSecretSurrogateConverter : IConverter<SealedSecret, SealedSecretSurrogate>
{
    public SealedSecret ConvertFromSurrogate(in SealedSecretSurrogate surrogate) => new()
    {
        Cipher = surrogate.Cipher,
        KeyId = surrogate.KeyId,
    };

    public SealedSecretSurrogate ConvertToSurrogate(in SealedSecret value) => new()
    {
        Cipher = value.Cipher,
        KeyId = value.KeyId,
    };
}

[GenerateSerializer, Alias("semantic.secret-ref")]
internal struct SecretRefSurrogate
{
    [Id(0)] public string Reference;
    [Id(1)] public string Label;
    [Id(2)] public SecretStatus Status;
}

[RegisterConverter]
internal sealed class SecretRefSurrogateConverter : IConverter<SecretRef, SecretRefSurrogate>
{
    public SecretRef ConvertFromSurrogate(in SecretRefSurrogate surrogate) => new()
    {
        Reference = surrogate.Reference,
        Label = surrogate.Label,
        Status = surrogate.Status,
    };

    public SecretRefSurrogate ConvertToSurrogate(in SecretRef value) => new()
    {
        Reference = value.Reference,
        Label = value.Label,
        Status = value.Status,
    };
}
