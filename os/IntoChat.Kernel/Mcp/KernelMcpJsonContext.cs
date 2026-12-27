using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Confirmation;
using IntoChat.Sdk.Tools.Confirmation;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Kernel.Mcp.Tools;
using IntoChat.Kernel.Sandbox;
using IntoChat.Sdk.AI.Resonance;
using IntoChat.Sdk.AI.Ino;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Catalog;
using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.Sandbox.Packages;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Diagnostics;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Host;
using IntoChat.Tools;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Sdk.UI.Host.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Shared;
using IntoChat.Sdk.UI.Protocol;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Sdk.UI.Host.Views;
using IntoChat.Units;
using IntoChat.Sdk.Sandbox.Host;
using IntoChat.Sdk.Sandbox.Install;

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
[JsonSerializable(typeof(IntoChat.Sdk.Tools.WorkUpdated))]
[JsonSerializable(typeof(IntoChat.Sdk.Tools.WorkUpdated[]))]
[JsonSerializable(typeof(IntoChat.Sdk.Tools.WorkStatus))]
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
[JsonSerializable(typeof(ArtCraftStudiosListResult))]
[JsonSerializable(typeof(ArtCraftStudioSummary))]
[JsonSerializable(typeof(ArtCraftStudioSummary[]))]
[JsonSerializable(typeof(ArtCraftStudioToolsResult))]
[JsonSerializable(typeof(ArtCraftToolCallResult))]
[JsonSerializable(typeof(ArtCraftWorkspaceListResult))]
[JsonSerializable(typeof(ArtCraftWorkspaceEntry))]
[JsonSerializable(typeof(ArtCraftWorkspaceEntry[]))]
[JsonSerializable(typeof(ArtCraftWorkspaceWriteResult))]
[JsonSerializable(typeof(ArtCraftWorkspaceReadResult))]
internal sealed partial class KernelMcpJsonContext : JsonSerializerContext;
