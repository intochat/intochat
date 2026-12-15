using System.Text.Json.Serialization;

namespace IntoChat.Mesh.Sync;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SyncManifest))]
[JsonSerializable(typeof(SyncPushBatch))]
[JsonSerializable(typeof(SyncPushResult))]
[JsonSerializable(typeof(SyncPullResult))]
[JsonSerializable(typeof(SyncEnvelope))]
public sealed partial class MeshSyncJson : JsonSerializerContext;
