using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.UI;

namespace IntoChat.Kernel.Sandbox;

internal sealed record ScriptCursorOpenWire(string[] Aliases, string? From);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SandboxEdgeEndpoints.EdgeSignalAck))]
[JsonSerializable(typeof(SandboxEdgeEndpoints.EdgeLogAck))]
[JsonSerializable(typeof(SandboxEdgeEndpoints.EdgeStreamError))]
[JsonSerializable(typeof(AppTokenService.TokenPayload))]
[JsonSerializable(typeof(ScriptCursorOpenWire))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(View))]
internal sealed partial class SandboxEdgeJsonContext : JsonSerializerContext;
