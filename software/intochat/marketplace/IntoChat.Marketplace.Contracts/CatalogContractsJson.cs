using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Apps.Scripts;
using IntoChat.Apps.Social;

namespace IntoChat.Apps;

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
[JsonSerializable(typeof(PortableBrainSnapshot))]
[JsonSerializable(typeof(BehaviorScriptManifest))]
public sealed partial class CatalogContractsJson : JsonSerializerContext;
