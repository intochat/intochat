using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Web.Search;

namespace IntoChat.Web;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SearxngResponse))]
[JsonSerializable(typeof(BraveResponse))]
[JsonSerializable(typeof(TavilyRequest))]
[JsonSerializable(typeof(TavilyResponse))]
[JsonSerializable(typeof(WikipediaSearchResponse))]
internal sealed partial class WebAotJsonContext : JsonSerializerContext;
