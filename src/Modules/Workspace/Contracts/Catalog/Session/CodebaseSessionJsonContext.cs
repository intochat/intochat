using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Apps.Session;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CodebaseSelection))]
[JsonSerializable(typeof(CodebaseSelectionChanged))]
[JsonSerializable(typeof(CodebaseSessionOpened))]
[JsonSerializable(typeof(CodebaseTasksChanged))]
[JsonSerializable(typeof(CodebaseTaskItem))]
[JsonSerializable(typeof(CodebaseTaskItem[]))]
[JsonSerializable(typeof(CodebaseSymbolHit))]
[JsonSerializable(typeof(CodebaseSymbolHit[]))]
[JsonSerializable(typeof(CodebaseFileLine))]
[JsonSerializable(typeof(CodebaseFileLine[]))]
[JsonSerializable(typeof(CodebaseSessionInfo))]
[JsonSerializable(typeof(CodebaseTrashResult))]
public sealed partial class CodebaseSessionJsonContext : JsonSerializerContext;
