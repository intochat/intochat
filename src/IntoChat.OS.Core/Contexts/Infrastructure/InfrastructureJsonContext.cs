using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Infrastructure.Qdrant;

namespace IntoChat.OS.Modules
{
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(string[]))]
    [JsonSerializable(typeof(bool))]
    [JsonSerializable(typeof(int))]
    [JsonSerializable(typeof(long))]
    [JsonSerializable(typeof(double))]
    [JsonSerializable(typeof(decimal))]
    [JsonSerializable(typeof(DateTimeOffset))]
    [JsonSerializable(typeof(QdrantCreateCollectionRequest))]
    [JsonSerializable(typeof(QdrantVectorParams))]
    [JsonSerializable(typeof(QdrantCreateIndexKeywordRequest))]
    [JsonSerializable(typeof(QdrantCreateIndexTenantRequest))]
    [JsonSerializable(typeof(QdrantTenantFieldSchema))]
    [JsonSerializable(typeof(QdrantUpsertPointsRequest))]
    [JsonSerializable(typeof(QdrantWirePoint))]
    [JsonSerializable(typeof(QdrantWirePoint[]))]
    [JsonSerializable(typeof(QdrantSearchRequest))]
    [JsonSerializable(typeof(QdrantScrollRequest))]
    [JsonSerializable(typeof(QdrantDeleteRequest))]
    [JsonSerializable(typeof(QdrantWireFilter))]
    [JsonSerializable(typeof(QdrantMustClause))]
    [JsonSerializable(typeof(QdrantMustClause[]))]
    [JsonSerializable(typeof(QdrantMatchValue))]
    [JsonSerializable(typeof(QdrantRangeValue))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsRootInput))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsFolderGrantInput))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsFolderGrant))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Microsoft.Windows.WindowsFolderGrant[]))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Notifications.NotificationListResponse))]
    [JsonSerializable(typeof(IntoChat.Sdk.NotificationRequest))]
    [JsonSerializable(typeof(IntoChat.Sdk.NotificationReceipt))]
    [JsonSerializable(typeof(IntoChat.Sdk.NotificationItem[]))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Cloud.CloudStorageBackendSpec))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Cloud.CloudStorageBackendSpec[]))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Cloud.IntoChatCloudSnapshot))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Secrets.Contracts.PinVaultEntryMeta))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Secrets.Contracts.PinVaultEntryMeta[]))]
    [JsonSerializable(typeof(IntoChat.OS.Modules.Infrastructure.Secrets.Contracts.PinVaultStatusSnapshot))]
    [JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerTierBudget))]
    [JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerTierBudget[]))]
    [JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerPodStatus))]
    [JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerPodStatus[]))]
    [JsonSerializable(typeof(IntoChat.CiRunners.CiRunnerPoolSnapshot))]
    internal sealed partial class InfrastructureJsonContext : JsonSerializerContext;
}

namespace IntoChat.OS.Modules.Infrastructure.Qdrant
{
    internal sealed record QdrantCreateCollectionRequest(
        [property: JsonPropertyName("vectors")] QdrantVectorParams Vectors);

    internal sealed record QdrantVectorParams(
        [property: JsonPropertyName("size")] int Size,
        [property: JsonPropertyName("distance")] string Distance);

    internal sealed record QdrantCreateIndexKeywordRequest(
        [property: JsonPropertyName("field_name")] string FieldName,
        [property: JsonPropertyName("field_schema")] string FieldSchema);

    internal sealed record QdrantCreateIndexTenantRequest(
        [property: JsonPropertyName("field_name")] string FieldName,
        [property: JsonPropertyName("field_schema")] QdrantTenantFieldSchema FieldSchema);

    internal sealed record QdrantTenantFieldSchema(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("is_tenant")] bool IsTenant);

    internal sealed record QdrantUpsertPointsRequest(
        [property: JsonPropertyName("points")] QdrantWirePoint[] Points);

    internal sealed record QdrantWirePoint(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("vector")] float[] Vector,
        [property: JsonPropertyName("payload")] Dictionary<string, JsonElement> Payload);

    internal sealed record QdrantSearchRequest(
        [property: JsonPropertyName("vector")] float[] Vector,
        [property: JsonPropertyName("limit")] int Limit,
        [property: JsonPropertyName("with_payload")] bool WithPayload,
        [property: JsonPropertyName("filter")] QdrantWireFilter? Filter);

    internal sealed record QdrantScrollRequest(
        [property: JsonPropertyName("limit")] int Limit,
        [property: JsonPropertyName("with_payload")] bool WithPayload,
        [property: JsonPropertyName("with_vector")] bool WithVector,
        [property: JsonPropertyName("filter")] QdrantWireFilter? Filter);

    internal sealed record QdrantDeleteRequest(
        [property: JsonPropertyName("filter")] QdrantWireFilter Filter);

    internal sealed record QdrantWireFilter(
        [property: JsonPropertyName("must")] QdrantMustClause[] Must);

    internal sealed record QdrantMustClause(
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("match")] QdrantMatchValue? Match = null,
        [property: JsonPropertyName("range")] QdrantRangeValue? Range = null);

    internal sealed record QdrantMatchValue(
        [property: JsonPropertyName("value")] string Value);

    internal sealed record QdrantRangeValue(
        [property: JsonPropertyName("gte")] long? Gte = null,
        [property: JsonPropertyName("lte")] long? Lte = null);
}
