using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Apps.Gallery;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(GalleryShowcaseCommand))]
[JsonSerializable(typeof(GallerySetDensity))]
internal sealed partial class GalleryJson : JsonSerializerContext;
