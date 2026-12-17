using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Apps.Social;

namespace IntoChat.OS.Modules.Apps;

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
public sealed partial class CatalogContractsJson : JsonSerializerContext;
