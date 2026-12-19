using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Sandbox.Wire;

internal sealed record SandboxStatusResponse(string Status, int LoadedApps);

internal sealed record SandboxErrorResponse(string Error);

internal sealed record SandboxTypedErrorResponse(string Error, string Kind);

internal sealed record SandboxDisallowedAssemblyResponse(string Error, string Kind, string? FileName);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SandboxStatusResponse))]
[JsonSerializable(typeof(SandboxErrorResponse))]
[JsonSerializable(typeof(SandboxTypedErrorResponse))]
[JsonSerializable(typeof(SandboxDisallowedAssemblyResponse))]
internal sealed partial class SandboxHostJsonContext : JsonSerializerContext;
