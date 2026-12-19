using System.Text.Json;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Units;

internal static partial class UnitLimits
{
    public static readonly TimeSpan ReactionTimeout = TimeSpan.FromSeconds(5);
    public const int MaxStateBytes = 2 * 1024 * 1024;
    internal static readonly JsonElement NoResult = ParseNullElement();

    private static JsonElement ParseNullElement()
    {
        using var doc = JsonDocument.Parse("null");
        return doc.RootElement.Clone();
    }

    public static void RequireFits<TState>(TState state, NeuronId id)
    {
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(state, typeof(TState));
        if (bytes.Length > MaxStateBytes)
        {
            throw new InvalidOperationException(
                $"State '{typeof(TState).Name}' of neuron '{id}' serialized to {bytes.Length} bytes, exceeding the {MaxStateBytes}-byte cap.");
        }
    }
}

internal static partial class UnitLog
{
    [LoggerMessage(EventId = 4140, EventName = "ViewNotStored", Level = LogLevel.Warning,
        Message = "View synapse {Synapse} returned {Type}, not a DigitalBrain.UI.View; its result is not stored or announced.")]
    public static partial void ViewNotStored(ILogger logger, string synapse, string type);

    [LoggerMessage(EventId = 4141, EventName = "ViewDeclaresBy", Level = LogLevel.Warning,
        Message = "View synapse {Synapse} declares the host-reserved \"by\" in a command's args; the view is refused and not published.")]
    public static partial void ViewDeclaresBy(ILogger logger, string synapse);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering initial synapse view failed.")]
    public static partial void InitialViewFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Publishing SynapseFailed signal failed.")]
    public static partial void PublishSynapseFailed(ILogger logger, Exception exception);
}
