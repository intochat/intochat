using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Identity.Relay;

public sealed record RemoteInvocationRequest(
    NeuronId Target,
    RuntimeInvocation Call,
    string CallerAccount,
    string CallerPrincipal,
    BrainId CallerBrain,
    bool OneWay = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RemoteViaProvenance? ViaProvenance = null);

public sealed record RemoteInvocationResponse(
    JsonElement? Result = null,
    string? ErrorType = null,
    string? ErrorMessage = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, Converters = [typeof(BrainIdJsonConverter), typeof(NeuronIdJsonConverter)])]
[JsonSerializable(typeof(BrainEnvelope))]
[JsonSerializable(typeof(BrainPublicKeys))]
[JsonSerializable(typeof(FriendCodeBundle))]
[JsonSerializable(typeof(ResolveFriendCodeRequest))]
[JsonSerializable(typeof(ResolveFriendCodeResponse))]
[JsonSerializable(typeof(BrainKeyRotationProof))]
[JsonSerializable(typeof(RemoteViaProvenance))]
[JsonSerializable(typeof(RemoteInvocationRequest))]
[JsonSerializable(typeof(RemoteInvocationResponse))]
public sealed partial class BrainRelayJsonContext : JsonSerializerContext
{
#pragma warning disable CA2255
    [ModuleInitializer]
    internal static void Initialize() => RuntimeProtocol.Register(Default);
#pragma warning restore CA2255
}
