using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Rules;
using IntoChat.Signals;

namespace IntoChat.Host.Runtime;

public sealed record OsNeuronRpcInvokeSignal(
    NeuronId Target,
    RuntimeInvocation Call,
    string CorrelationId) : Signal;

public sealed record OsNeuronRpcReplySignal(
    string CorrelationId,
    bool Succeeded,
    byte[]? ResultUtf8,
    byte[][]? StreamItemsUtf8,
    string? ErrorType,
    string? ErrorMessage,
    string? ErrorDetail = null) : Signal;

public sealed record OsNeuronReminderSignal(string Name) : Signal;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OsNeuronRpcInvokeSignal))]
[JsonSerializable(typeof(OsNeuronRpcReplySignal))]
[JsonSerializable(typeof(OsNeuronReminderSignal))]
[JsonSerializable(typeof(Rejected))]
[JsonSerializable(typeof(HostBrainStorage))]
[JsonSerializable(typeof(BrainState))]
[JsonSerializable(typeof(Owner))]
[JsonSerializable(typeof(Created))]
[JsonSerializable(typeof(Activated))]
[JsonSerializable(typeof(Claimed))]
[JsonSerializable(typeof(InstanceCreated))]
[JsonSerializable(typeof(InstanceRetired))]
[JsonSerializable(typeof(TypeAdded))]
[JsonSerializable(typeof(RuntimeInvocation))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement[]))]
public sealed partial class OsRuntimeBridgeJsonContext : JsonSerializerContext;
