using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Apps.Tasks;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(TasksWorkspaceState))]
internal sealed partial class TasksAppJsonContext : JsonSerializerContext;
