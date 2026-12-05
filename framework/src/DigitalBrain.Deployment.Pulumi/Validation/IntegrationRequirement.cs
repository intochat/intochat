using Pulumi;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Declarative requirement descriptor for an integration module during preflight validation and deployment.
/// </summary>
/// <param name="IntegrationId">Unique lowercase integration identifier (e.g. <c>github</c>, <c>linear</c>).</param>
/// <param name="Scope">Container scope permitted to consume this integration's secrets.</param>
/// <param name="RequiredSettings">Non-secret configuration variables required when the integration is enabled.</param>
/// <param name="RequiredSecrets">Secret names (either <c>KV_*</c> env form or kebab-case vault form) required when enabled.</param>
/// <param name="OptionalSecrets">Optional secret names bound only when supplied or already present in Key Vault.</param>
public sealed record IntegrationRequirement(
    string IntegrationId,
    TargetAppScope Scope,
    string[] RequiredSettings,
    string[] RequiredSecrets,
    string[] OptionalSecrets);

/// <summary>
/// Describes a Key Vault-backed secret reference and container environment variable binding.
/// </summary>
/// <param name="SecretName">Container App secret identifier (lowercase kebab-case).</param>
/// <param name="EnvVarName">Container environment variable name mapped via <c>SecretRef</c>.</param>
/// <param name="VaultSecretUri">Key Vault secret URI (<c>https://{vault}.vault.azure.net/secrets/{name}</c>).</param>
/// <param name="Scope">Target container scope permitted to receive this secret.</param>
/// <param name="IdentityId">Optional user-assigned managed identity resource ID used to fetch the secret.</param>
public sealed record ContainerSecretReference(
    string SecretName,
    string EnvVarName,
    Input<string> VaultSecretUri,
    TargetAppScope Scope,
    Input<string>? IdentityId = null);
