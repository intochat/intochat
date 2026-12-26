using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Storage.Operations;

public enum OperationPhase
{
    Running = 0,
    PendingApproval = 1,
    Completed = 2,
}

[GenerateSerializer, Immutable]
public readonly record struct OperationId([property: Id(0)] string Value)
{
    public override string ToString() => Value ?? string.Empty;
}

[GenerateSerializer]
public abstract record OperationPlan([property: Id(0)] bool DryRun)
{
    [JsonIgnore]
    public virtual ReadOnlyMemory<byte>? Payload => null;

    public virtual OperationPlan Persisted() => this;

    public virtual OperationPlan WithPayload(ReadOnlyMemory<byte> payload) => this;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(Succeeded), "succeeded")]
[JsonDerivedType(typeof(Failed), "failed")]
[JsonDerivedType(typeof(Cancelled), "cancelled")]
[JsonDerivedType(typeof(Planned), "planned")]
public abstract record OperationResult
{
    private OperationResult() { }

    public sealed record Succeeded : OperationResult;

    public sealed record Failed(string Code, string Message) : OperationResult;

    public sealed record Cancelled : OperationResult;

    public sealed record Planned(IReadOnlyList<string> Steps) : OperationResult;
}

public sealed record OperationView(
    OperationId Id,
    string Kind,
    string Origin,
    double Fraction,
    OperationResult? Result,
    DateTimeOffset Started,
    string? TraceId,
    OperationPhase Phase = OperationPhase.Running,
    string? ApprovalPlanId = null);
