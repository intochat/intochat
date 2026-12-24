using System.Text.Json.Serialization;
using IntoChat.Modules.Infrastructure.Cloud;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.Modules.Notifications;
using IntoChat.Sdk;

namespace IntoChat.Modules;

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
[JsonSerializable(typeof(NotificationListResponse))]
[JsonSerializable(typeof(NotificationRequest))]
[JsonSerializable(typeof(NotificationReceipt))]
[JsonSerializable(typeof(NotificationItem[]))]
[JsonSerializable(typeof(CloudStorageBackendSpec))]
[JsonSerializable(typeof(CloudStorageBackendSpec[]))]
[JsonSerializable(typeof(IntoChatCloudSnapshot))]
[JsonSerializable(typeof(PinVaultEntryMeta))]
[JsonSerializable(typeof(PinVaultEntryMeta[]))]
[JsonSerializable(typeof(PinVaultStatusSnapshot))]
internal sealed partial class InfrastructureJsonContext : JsonSerializerContext;
