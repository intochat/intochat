using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Modules.Apps.Social;

namespace IntoChat.Modules.Apps;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ProfileState))]
[JsonSerializable(typeof(ProfilePostItem))]
[JsonSerializable(typeof(Audience))]
[JsonSerializable(typeof(PostDraft))]
[JsonSerializable(typeof(SocialPost))]
[JsonSerializable(typeof(SocialPost[]))]
[JsonSerializable(typeof(PostPage))]
[JsonSerializable(typeof(AppTile))]
[JsonSerializable(typeof(AppTile[]))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor))]
[JsonSerializable(typeof(MarketplaceSourceDescriptor[]))]
public sealed partial class CatalogContractsJson : JsonSerializerContext;
