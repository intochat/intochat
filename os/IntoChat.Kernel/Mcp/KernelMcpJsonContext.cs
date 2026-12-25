using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Identity;
using IntoChat.Confirmation;
using IntoChat.Host.Http.Surface;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Kernel.Sandbox;
using IntoChat.AI.Decisions;
using IntoChat.Apps;
using IntoChat.Tools;
using IntoChat.Sdk;
using IntoChat.UI;
using IntoChat.UI.Protocol;
using IntoChat.UI.Protocol.Screens;
using IntoChat.Units;

namespace IntoChat.Kernel.Mcp;

public sealed record ApiErrorResponse(string Error);

internal sealed record RelateQueryWireRequest(string? Cypher, Dictionary<string, JsonElement>? Parameters);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ApiErrorResponse))]
[JsonSerializable(typeof(RelateQueryWireRequest))]
[JsonSerializable(typeof(AppTokenService.TokenPayload))]
[JsonSerializable(typeof(IReadOnlyList<NeuronInstance>))]
[JsonSerializable(typeof(NeuronInstance[]))]
[JsonSerializable(typeof(NeuronInstance))]
[JsonSerializable(typeof(IReadOnlyList<NeuronTypeHit>))]
[JsonSerializable(typeof(NeuronTypeHit[]))]
[JsonSerializable(typeof(NeuronTypeHit))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(View))]
[JsonSerializable(typeof(PublishedView))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(Member))]
[JsonSerializable(typeof(Grant))]
[JsonSerializable(typeof(Grant[]))]
[JsonSerializable(typeof(IReadOnlyList<Grant>))]
[JsonSerializable(typeof(ConfirmationRequested))]
[JsonSerializable(typeof(ConfirmationRequested[]))]
[JsonSerializable(typeof(ConfirmationRequest))]
[JsonSerializable(typeof(ConfirmationAnswer))]
[JsonSerializable(typeof(SignalWaitResult))]
[JsonSerializable(typeof(IReadOnlyList<ScreenSummary>))]
[JsonSerializable(typeof(ScreenSummary[]))]
[JsonSerializable(typeof(ScreenSummary))]
[JsonSerializable(typeof(ScreenSnapshot))]
[JsonSerializable(typeof(ScreenActionResult))]
[JsonSerializable(typeof(ToolDescriptor))]
[JsonSerializable(typeof(ToolDescriptor[]))]
[JsonSerializable(typeof(ToolBlob))]
[JsonSerializable(typeof(ToolBlob[]))]
[JsonSerializable(typeof(IntoChat.Kernel.RuntimeShutdownEndpoints.RuntimeStatusPayload))]
[JsonSerializable(typeof(IntoChat.Kernel.RuntimeShutdownEndpoints.RuntimeShutdownPayload))]
[JsonSerializable(typeof(IntoChat.Signals.WorkUpdated))]
[JsonSerializable(typeof(IntoChat.Signals.WorkUpdated[]))]
[JsonSerializable(typeof(IntoChat.Signals.WorkStatus))]
[JsonSerializable(typeof(DecisionOutcomeResult))]
[JsonSerializable(typeof(BrainSynapseDto))]
[JsonSerializable(typeof(BrainSynapseDto[]))]
[JsonSerializable(typeof(BrainSynapseInputDto))]
[JsonSerializable(typeof(BrainSynapseInputDto[]))]
[JsonSerializable(typeof(BrainImpulseDto))]
[JsonSerializable(typeof(BrainImpulseDto[]))]
[JsonSerializable(typeof(BrainMountResult))]
[JsonSerializable(typeof(BrainSendResult))]
[JsonSerializable(typeof(BrainPropagateResult))]
[JsonSerializable(typeof(BrainLearnResult))]
[JsonSerializable(typeof(BrainMergeResult))]
[JsonSerializable(typeof(BrainReloadResult))]
internal sealed partial class KernelMcpJsonContext : JsonSerializerContext;
