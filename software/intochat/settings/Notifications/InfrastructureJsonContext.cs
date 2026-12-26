using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Software.Settings.Internal.Settings;
using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Rendering;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Sdk.Storage;

namespace IntoChat.Software.Settings.Notifications;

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
[JsonSerializable(typeof(IntoChat.Sdk.AI.ModelRole), TypeInfoPropertyName = "AiModelRole")]
[JsonSerializable(typeof(IntoChat.Sdk.AI.Models.ModelRole), TypeInfoPropertyName = "CatalogModelRole")]
[JsonSerializable(typeof(SettingsAppState))]
[JsonSerializable(typeof(IntoChat.Sdk.Sandbox.Apps.CompanionConfig))]
[JsonSerializable(typeof(IntoChat.Sdk.Sandbox.Apps.CompanionChanged))]
internal sealed partial class InfrastructureJsonContext : JsonSerializerContext;
