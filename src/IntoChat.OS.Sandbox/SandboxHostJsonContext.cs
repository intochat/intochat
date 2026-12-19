using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Sandbox.Wasm;

namespace IntoChat.OS.Sandbox.Wire;

internal sealed record SandboxStatusResponse(string Status, int LoadedApps);

internal sealed record SandboxErrorResponse(string Error);

internal sealed record SandboxTypedErrorResponse(string Error, string Kind);

internal sealed record SandboxDisallowedAssemblyResponse(string Error, string Kind, string? FileName);

internal sealed record ExecuteWasmWireRequest(
    string ModuleId,
    string WasmBinaryBase64,
    string Entrypoint,
    ulong MaxFuel,
    bool RequireOutOfProcessIsolation = true);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SandboxStatusResponse))]
[JsonSerializable(typeof(SandboxErrorResponse))]
[JsonSerializable(typeof(SandboxTypedErrorResponse))]
[JsonSerializable(typeof(SandboxDisallowedAssemblyResponse))]
[JsonSerializable(typeof(ExecuteWasmWireRequest))]
[JsonSerializable(typeof(WasmSynapseExecutionResult))]
internal sealed partial class SandboxHostJsonContext : JsonSerializerContext;
