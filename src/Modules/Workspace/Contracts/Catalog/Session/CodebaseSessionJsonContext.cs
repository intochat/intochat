using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;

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
[JsonSerializable(typeof(GiTurnReceipt))]
[JsonSerializable(typeof(GiTurnReceipt[]))]
[JsonSerializable(typeof(DecisionOutcomeResult))]
[JsonSerializable(typeof(CodebaseBuildOracleReport))]
[JsonSerializable(typeof(CodebaseAtlasNode))]
[JsonSerializable(typeof(CodebaseAtlasNode[]))]
[JsonSerializable(typeof(CodebaseAtlasEdge))]
[JsonSerializable(typeof(CodebaseAtlasEdge[]))]
[JsonSerializable(typeof(CodebaseAtlasSnapshot))]
public sealed partial class CodebaseSessionJsonContext : JsonSerializerContext;
