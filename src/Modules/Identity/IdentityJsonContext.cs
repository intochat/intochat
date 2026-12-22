using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Integrations;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Secrets;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Modules.Identity.Connections;
using IntoChat.Modules.Identity.Contracts.Entries;
using IntoChat.Modules.Identity.Directory;
using IntoChat.Modules.Identity.Entries;
using IntoChat.Modules.Identity.Handles;
using IntoChat.Modules.Identity.Integrations;
using IntoChat.Modules.Identity.Secrets;

namespace IntoChat.Modules.Identity;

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
[JsonSerializable(typeof(HandlePayload))]
[JsonSerializable(typeof(DeploymentStorageIdentity.StorageBinding))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Grant))]
[JsonSerializable(typeof(Grant[]))]
[JsonSerializable(typeof(IReadOnlyList<Grant>))]
[JsonSerializable(typeof(Member))]
[JsonSerializable(typeof(IdentityEndpoints.BrainSelection))]
[JsonSerializable(typeof(IdentityEndpoints.ClaimBrainRequest))]
[JsonSerializable(typeof(IdentityEndpoints.LocalPresenceRequest))]
[JsonSerializable(typeof(IdentityEndpoints.LoginRequest))]
[JsonSerializable(typeof(IdentityEndpoints.RegisterRequest))]
[JsonSerializable(typeof(IdentityEndpoints.RevokeGrant))]
[JsonSerializable(typeof(IdentityEndpoints.BrainView))]
[JsonSerializable(typeof(List<IdentityEndpoints.BrainView>))]
[JsonSerializable(typeof(IdentityEndpoints.IdentityCodeErrorPayload))]
[JsonSerializable(typeof(IdentityEndpoints.IdentityOkResponse))]
[JsonSerializable(typeof(IdentityEndpoints.IdentityResidencyPayload))]
[JsonSerializable(typeof(IdentityEndpoints.IdentityClaimResponse))]
[JsonSerializable(typeof(IdentityEndpoints.IdentitySessionResponse))]
[JsonSerializable(typeof(IdentityEndpoints.IdentityBrainResidencyResponse))]
[JsonSerializable(typeof(EntryInput))]
[JsonSerializable(typeof(EntrySummary[]))]
[JsonSerializable(typeof(ConfigureRegistrationInput))]
[JsonSerializable(typeof(IntegrationCatalogEntry[]))]
[JsonSerializable(typeof(IntegrationSnapshot))]
[JsonSerializable(typeof(ConnectorCatalogEntry[]))]
[JsonSerializable(typeof(IntegrationCapability[]))]
[JsonSerializable(typeof(ConnectionView))]
[JsonSerializable(typeof(List<ConnectionView>))]
[JsonSerializable(typeof(ConnectionRef[]))]
[JsonSerializable(typeof(ConnectInput))]
[JsonSerializable(typeof(LoginInput))]
[JsonSerializable(typeof(DeviceStartInput))]
[JsonSerializable(typeof(DevicePollInput))]
[JsonSerializable(typeof(LoginUrlResponse))]
[JsonSerializable(typeof(OAuthDeviceStartResult))]
[JsonSerializable(typeof(OAuthDevicePollResult))]
[JsonSerializable(typeof(SecretInput))]
[JsonSerializable(typeof(SecretRef))]
internal sealed partial class IdentityJsonContext : JsonSerializerContext;
