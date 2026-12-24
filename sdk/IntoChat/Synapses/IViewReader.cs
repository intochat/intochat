using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Kernel;

namespace IntoChat.Units;

[NeuronAlias("synapse.view")]
public interface IViewReader
{
    [Orleans.Concurrency.ReadOnly]
    Task<PublishedView?> Read(string alias);
}

[GenerateSerializer, Alias("ui.published-view")]
public sealed record PublishedView([property: Id(0)] string Alias, [property: Id(1)] long Generation, [property: Id(2)] JsonElement View);

public sealed class ActivationRefusedException : InvalidOperationException
{
    public const string Stale = "Stale";

    public const string UnknownNode = "UnknownNode";

    public const string NoEmit = "NoEmit";

    public const string UnknownChild = "UnknownChild";

    public const string NoChildren = "NoChildren";

    public const string SlotUnbound = "slot.unbound";

    public const string Unspecified = "Unspecified";

    public ActivationRefusedException(string reason) : base($"The activation was refused: {reason}.") => Reason = reason;

    public ActivationRefusedException(string reason, string message) : base(message) => Reason = reason;

    public ActivationRefusedException() : this(Unspecified) { }

    public ActivationRefusedException(string message, Exception inner) : base(message, inner) => Reason = Unspecified;

    public string Reason { get; }
}

internal sealed record EmittedSignal(string Alias, JsonElement Payload) : Signal, IUntypedSignal
{
    public bool Equals(EmittedSignal? other) => other is not null && string.Equals(Alias, other.Alias, StringComparison.Ordinal)
        && string.Equals(Payload.GetRawText(), other.Payload.GetRawText(), StringComparison.Ordinal);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Alias);
}
