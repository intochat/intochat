using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pulumi;
using Pulumi.AzureNative.Authorization;

namespace DigitalBrain.Deployment.Pulumi;

/// <summary>
/// Built-in Azure RBAC role definition GUIDs used across deployment stacks.
/// </summary>
public static class AzureRoleDefinitionIds
{
    /// <summary>Key Vault Secrets User (<c>4633458b-17de-408a-b874-0445c86b69e6</c>).</summary>
    public const string KeyVaultSecretsUser = "4633458b-17de-408a-b874-0445c86b69e6";

    /// <summary>Storage Blob Data Contributor (<c>ba92f5b4-2d11-453d-a403-e96b0029c9fe</c>).</summary>
    public const string StorageBlobDataContributor = "ba92f5b4-2d11-453d-a403-e96b0029c9fe";

    /// <summary>Storage Queue Data Contributor (<c>974c5e8b-45b9-4653-ba55-5f855dd0fb88</c>).</summary>
    public const string StorageQueueDataContributor = "974c5e8b-45b9-4653-ba55-5f855dd0fb88";

    /// <summary>Storage Table Data Contributor (<c>0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3</c>).</summary>
    public const string StorageTableDataContributor = "0a9a7e1f-b9d0-4cc4-a60d-0319b160aaa3";

    /// <summary>AcrPull (<c>7f951dda-4ed3-4680-a7ca-43fe172d538d</c>).</summary>
    public const string AcrPull = "7f951dda-4ed3-4680-a7ca-43fe172d538d";

    /// <summary>Cognitive Services OpenAI User (<c>5e0bd9bd-7b93-4f28-af87-19fc36ad61bd</c>).</summary>
    public const string CognitiveServicesOpenAiUser = "5e0bd9bd-7b93-4f28-af87-19fc36ad61bd";

    /// <summary>Cognitive Services User (<c>a97b65f3-24c7-4388-baec-2e87135dc908</c>).</summary>
    public const string CognitiveServicesUser = "a97b65f3-24c7-4388-baec-2e87135dc908";
}

/// <summary>
/// Typed factory for deterministic GUID v5 Azure RBAC <see cref="RoleAssignment"/> resources.
/// </summary>
public static class RoleAssignmentFactory
{
    // RFC 4122 DNS namespace UUID (big-endian network byte order): 6ba7b810-9dad-11d1-80b4-00c04fd430c8
    private static readonly byte[] Rfc4122NamespaceBytes =
    [
        0x6b, 0xa7, 0xb8, 0x10, 0x9d, 0xad, 0x11, 0xd1,
        0x80, 0xb4, 0x00, 0xc0, 0x4f, 0xd4, 0x30, 0xc8,
    ];

    /// <summary>
    /// Computes an RFC 4122 version 5 (SHA-1) deterministic GUID for the given seed string.
    /// </summary>
    public static Guid CreateDeterministicGuid(string seed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seed);

        var nameBytes = Encoding.UTF8.GetBytes(seed);
        var buffer = new byte[Rfc4122NamespaceBytes.Length + nameBytes.Length];
        Rfc4122NamespaceBytes.CopyTo(buffer, 0);
        nameBytes.CopyTo(buffer, Rfc4122NamespaceBytes.Length);

#pragma warning disable CA5350 // RFC 4122 UUID v5 specifies SHA-1 for deterministic identifier derivation (non-secret).
        var hash = SHA1.HashData(buffer);
#pragma warning restore CA5350

        Span<byte> uuidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(uuidBytes);
        uuidBytes[6] = (byte)((uuidBytes[6] & 0x0F) | 0x50);
        uuidBytes[8] = (byte)((uuidBytes[8] & 0x3F) | 0x80);

        var hex = Convert.ToHexStringLower(uuidBytes);
        var formatted = string.Create(
            CultureInfo.InvariantCulture,
            $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..32]}");
        return Guid.ParseExact(formatted, "D");
    }

    /// <summary>
    /// Creates an Azure RBAC <see cref="RoleAssignment"/> with a deterministic GUID v5 name.
    /// </summary>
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

        return new RoleAssignment(
            logicalName,
            new RoleAssignmentArgs
            {
                RoleAssignmentName = roleAssignmentGuid,
                Scope = scope,
                PrincipalId = principalId,
                PrincipalType = principalType ?? PrincipalType.ServicePrincipal,
                RoleDefinitionId = roleDefinitionId,
            },
            options);
    }

    /// <summary>Assigns <c>Key Vault Secrets User</c> at the specified scope.</summary>
    public static RoleAssignment AssignKeyVaultSecretsUser(
        string logicalName,
        string assignmentSeed,
        Input<string> keyVaultScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            keyVaultScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.KeyVaultSecretsUser,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>Storage Blob Data Contributor</c> at the specified scope.</summary>
    public static RoleAssignment AssignStorageBlobDataContributor(
        string logicalName,
        string assignmentSeed,
        Input<string> storageScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            storageScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.StorageBlobDataContributor,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>Storage Queue Data Contributor</c> at the specified scope.</summary>
    public static RoleAssignment AssignStorageQueueDataContributor(
        string logicalName,
        string assignmentSeed,
        Input<string> storageScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            storageScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.StorageQueueDataContributor,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>Storage Table Data Contributor</c> at the specified scope.</summary>
    public static RoleAssignment AssignStorageTableDataContributor(
        string logicalName,
        string assignmentSeed,
        Input<string> storageScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            storageScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.StorageTableDataContributor,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>AcrPull</c> at the specified registry scope.</summary>
    public static RoleAssignment AssignAcrPull(
        string logicalName,
        string assignmentSeed,
        Input<string> registryScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            registryScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.AcrPull,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>Cognitive Services OpenAI User</c> at the specified Azure AI Foundry / Cognitive Services scope.</summary>
    public static RoleAssignment AssignCognitiveServicesOpenAiUser(
        string logicalName,
        string assignmentSeed,
        Input<string> aiFoundryScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            aiFoundryScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.CognitiveServicesOpenAiUser,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>Assigns <c>Cognitive Services User</c> at the specified Azure AI Foundry / Cognitive Services scope.</summary>
    public static RoleAssignment AssignCognitiveServicesUser(
        string logicalName,
        string assignmentSeed,
        Input<string> aiFoundryScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
        => Assign(
            logicalName,
            assignmentSeed,
            aiFoundryScope,
            principalId,
            subscriptionId,
            AzureRoleDefinitionIds.CognitiveServicesUser,
            PrincipalType.ServicePrincipal,
            options);

    /// <summary>
    /// Assigns <c>Cognitive Services OpenAI User</c> and <c>Cognitive Services User</c> roles so a workload
    /// Managed Identity can authenticate via Entra ID (<c>DefaultAzureCredential</c>) for OpenAI, AIServices,
    /// Realtime, Audio, and Foundry MaaS model deployments with zero static API keys.
    /// </summary>
    public static IReadOnlyList<RoleAssignment> AssignAiFoundryInferenceRoles(
        string logicalNamePrefix,
        string assignmentSeed,
        Input<string> aiFoundryScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);
        return
        [
            AssignCognitiveServicesOpenAiUser($"{logicalNamePrefix}-openai-user", $"{assignmentSeed}|openai-user", aiFoundryScope, principalId, subscriptionId, options),
            AssignCognitiveServicesUser($"{logicalNamePrefix}-cog-user", $"{assignmentSeed}|cog-user", aiFoundryScope, principalId, subscriptionId, options),
        ];
    }

    /// <summary>
    /// Assigns Blob, Queue, and Table Data Contributor roles for a principal on a Storage Account.
    /// </summary>
    public static IReadOnlyList<RoleAssignment> AssignStandardStorageDataRoles(
        string logicalNamePrefix,
        string assignmentSeed,
        Input<string> storageScope,
        Input<string> principalId,
        string subscriptionId,
        CustomResourceOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalNamePrefix);
        return
        [
            AssignStorageBlobDataContributor($"{logicalNamePrefix}-blob", assignmentSeed, storageScope, principalId, subscriptionId, options),
            AssignStorageQueueDataContributor($"{logicalNamePrefix}-queue", assignmentSeed, storageScope, principalId, subscriptionId, options),
            AssignStorageTableDataContributor($"{logicalNamePrefix}-table", assignmentSeed, storageScope, principalId, subscriptionId, options),
        ];
    }
}
