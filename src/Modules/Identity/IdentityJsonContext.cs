using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Entries;
using IntoChat.OS.Modules.Identity.Handles;
using IntoChat.OS.Modules.Identity.Integrations;
using IntoChat.OS.Modules.Identity.Secrets;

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
