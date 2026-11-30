using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.UI;

namespace IntoChat.OS.Kernel.Sandbox;

// Kernel-only payloads of the sandbox edge; the shared wire records live in SandboxWireJsonContext.
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SandboxEdgeEndpoints.EdgeSignalAck))]
[JsonSerializable(typeof(SandboxEdgeEndpoints.EdgeLogAck))]
[JsonSerializable(typeof(View))]
internal sealed partial class SandboxEdgeJsonContext : JsonSerializerContext;
