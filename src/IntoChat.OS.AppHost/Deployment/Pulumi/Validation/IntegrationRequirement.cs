using Pulumi;

namespace DigitalBrain.Deployment.Pulumi;

public sealed record IntegrationRequirement(
    string IntegrationId,
    TargetAppScope Scope,
    string[] RequiredSettings,
    string[] RequiredSecrets,
    string[] OptionalSecrets);

public sealed record ContainerSecretReference(
    string SecretName,
    string EnvVarName,
    Input<string> VaultSecretUri,
    TargetAppScope Scope,
    Input<string>? IdentityId = null);
