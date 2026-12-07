using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Identity.Directory;

namespace IntoChat.OS.Modules.Identity;

internal sealed record IdentityErrorPayload(string Error);

internal sealed record IdentityCodePayload(string Code);

internal sealed record AuthCapabilitiesPayload(bool PasswordLogin, bool SelfRegister, bool GoogleSignIn, bool BasicBootstrap);

internal sealed record ClaimPromptPayload(
    string Code,
    bool RequiresClaim,
    string Capability,
    string? Resource,
    string Message,
    int? RemainingTurns,
    string ClaimEndpoint);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(IdentityErrorPayload))]
[JsonSerializable(typeof(IdentityCodePayload))]
[JsonSerializable(typeof(AuthCapabilitiesPayload))]
[JsonSerializable(typeof(ClaimPromptPayload))]
[JsonSerializable(typeof(DeploymentStorageIdentity.StorageBinding))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class IdentityJsonContext : JsonSerializerContext;
