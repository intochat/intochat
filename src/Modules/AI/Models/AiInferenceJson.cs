using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.AI.Models;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ModelSelection))]
[JsonSerializable(typeof(InferenceOverride))]
internal sealed partial class AiInferenceJson : JsonSerializerContext;

// Default (PascalCase) options to preserve the exact SHA-256 revision hash of ResolvedModel.
[JsonSerializable(typeof(ResolvedModel))]
internal sealed partial class AiRevisionJson : JsonSerializerContext;
