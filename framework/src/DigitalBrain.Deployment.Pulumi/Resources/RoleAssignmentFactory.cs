using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pulumi;
using Pulumi.AzureNative.Authorization;

namespace DigitalBrain.Deployment.Pulumi;

public enum AzureRbacRole
{
    KeyVaultSecretsUser,
    StorageBlobDataContributor,
    StorageQueueDataContributor,
    StorageTableDataContributor,
    AcrPull,
    CognitiveServicesOpenAiUser,
    CognitiveServicesUser,
}

public static class AzureRoleDefinitionIds
{
    public const string KeyVaultSecretsUser = "4633458b-17de-408a-b874-0445c86b69e6";
    public const string StorageBlobDataContributor = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";
    public const string StorageQueueDataContributor = "974c5e8b-45b9-4653-ba55-5f855dd0fb88";
    public const string StorageTableDataContributor = "0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3";
    public const string AcrPull = "7f951dda-4ed3-4680-a7ca-43fe172d538d";
    public const string CognitiveServicesOpenAiUser = "5e0bd9bd-7b93-4f28-af87-19fc36ad61bd";
    public const string CognitiveServicesUser = "a97b65f3-24c7-4388-baec-2e87135dc908";
}

public static class RoleAssignmentFactory
{
    private static readonly byte[] Rfc4122NamespaceBytes =
    [
        0x6b, 0xa7, 0xb8, 0x10, 0x9d, 0xad, 0x11, 0xd1,
        0x80, 0xb4, 0x00, 0xc0, 0x4f, 0xd4, 0x30, 0xc8,
    ];

    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms", Justification = "RFC 4122 UUID v5 requires SHA-1 for deterministic non-secret identifiers.")]
    public static Guid CreateDeterministicGuid(string seed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seed);
        var nameBytes = Encoding.UTF8.GetBytes(seed);
        var buffer = new byte[Rfc4122NamespaceBytes.Length + nameBytes.Length];
        Rfc4122NamespaceBytes.CopyTo(buffer, 0);
        nameBytes.CopyTo(buffer, Rfc4122NamespaceBytes.Length);

        var hash = SHA1.HashData(buffer);
        Span<byte> uuidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(uuidBytes);
        uuidBytes[6] = (byte)((uuidBytes[6] & 0x0F) | 0x50);
        uuidBytes[8] = (byte)((uuidBytes[8] & 0x3F) | 0x80);
        return new Guid(uuidBytes, bigEndian: true);
    }

    public static RoleAssignment Assign(
        string logicalName,
        string assignmentSeed,
        Input<string> scope,
        Input<string> principalId,
        string subscriptionId,
        string roleDefinitionGuid,
        PrincipalType? principalType = null,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalName);
        ArgumentException.ThrowIfNullOrWhiteSpace(assignmentSeed);
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(principalId);
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roleDefinitionGuid);

        var roleAssignmentGuid = CreateDeterministicGuid($"{assignmentSeed}|{roleDefinitionGuid}").ToString("D", CultureInfo.InvariantCulture);
        var roleDefinitionId = $"/subscriptions/{subscriptionId.Trim()}/providers/Microsoft.Authorization/roleDefinitions/{roleDefinitionGuid.Trim()}";
        return new RoleAssignment(logicalName, new RoleAssignmentArgs
        {
            RoleAssignmentName = roleAssignmentGuid,
            Scope = scope,
            PrincipalId = principalId,
            PrincipalType = principalType ?? PrincipalType.ServicePrincipal,
            RoleDefinitionId = roleDefinitionId,
        }, options);
    }

    public static RoleAssignment AssignRole(AzureRbacRole role, string logicalName, string assignmentSeed, Input<string> scope, Input<string> principalId, string subscriptionId, CustomResourceOptions? options = null)
        => Assign(logicalName, assignmentSeed, scope, principalId, subscriptionId, RoleGuid(role), PrincipalType.ServicePrincipal, options);

    public static RoleAssignment AssignKeyVaultSecretsUser(string logicalName, string assignmentSeed, Input<string> keyVaultScope, Input<string> principalId, string subscriptionId, CustomResourceOptions? options = null)
        => AssignRole(AzureRbacRole.KeyVaultSecretsUser, logicalName, assignmentSeed, keyVaultScope, principalId, subscriptionId, options);

    public static RoleAssignment AssignAcrPull(string logicalName, string assignmentSeed, Input<string> registryScope, Input<string> principalId, string subscriptionId, CustomResourceOptions? options = null)
        => AssignRole(AzureRbacRole.AcrPull, logicalName, assignmentSeed, registryScope, principalId, subscriptionId, options);

    public static IReadOnlyList<RoleAssignment> AssignAiFoundryInferenceRoles(string logicalNamePrefix, string assignmentSeed, Input<string> aiFoundryScope, Input<string> principalId, string subscriptionId, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);
        return
        [
            AssignRole(AzureRbacRole.CognitiveServicesOpenAiUser, $"{logicalNamePrefix}-openai-user", $"{assignmentSeed}|openai-user", aiFoundryScope, principalId, subscriptionId, options),
            AssignRole(AzureRbacRole.CognitiveServicesUser, $"{logicalNamePrefix}-cog-user", $"{assignmentSeed}|cog-user", aiFoundryScope, principalId, subscriptionId, options),
        ];
    }

    public static IReadOnlyList<RoleAssignment> AssignStandardStorageDataRoles(string logicalNamePrefix, string assignmentSeed, Input<string> storageScope, Input<string> principalId, string subscriptionId, CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);
        return
        [
            AssignRole(AzureRbacRole.StorageBlobDataContributor, $"{logicalNamePrefix}-blob", assignmentSeed, storageScope, principalId, subscriptionId, options),
            AssignRole(AzureRbacRole.StorageQueueDataContributor, $"{logicalNamePrefix}-queue", assignmentSeed, storageScope, principalId, subscriptionId, options),
            AssignRole(AzureRbacRole.StorageTableDataContributor, $"{logicalNamePrefix}-table", assignmentSeed, storageScope, principalId, subscriptionId, options),
        ];
    }

    private static string RoleGuid(AzureRbacRole role) => role switch
    {
        AzureRbacRole.KeyVaultSecretsUser => AzureRoleDefinitionIds.KeyVaultSecretsUser,
        AzureRbacRole.StorageBlobDataContributor => AzureRoleDefinitionIds.StorageBlobDataContributor,
        AzureRbacRole.StorageQueueDataContributor => AzureRoleDefinitionIds.StorageQueueDataContributor,
        AzureRbacRole.StorageTableDataContributor => AzureRoleDefinitionIds.StorageTableDataContributor,
        AzureRbacRole.AcrPull => AzureRoleDefinitionIds.AcrPull,
        AzureRbacRole.CognitiveServicesOpenAiUser => AzureRoleDefinitionIds.CognitiveServicesOpenAiUser,
        AzureRbacRole.CognitiveServicesUser => AzureRoleDefinitionIds.CognitiveServicesUser,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };
}
