using System.Text.Json.Serialization;
using IntoChat.Modules.AI.Memory;

namespace IntoChat.Memory;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BrainMemoryTurnPack))]
[JsonSerializable(typeof(BrainMemoryHit))]
[JsonSerializable(typeof(BrainMemoryHit[]))]
[JsonSerializable(typeof(BrainMemoryDetail))]
[JsonSerializable(typeof(PersonBriefResult))]
[JsonSerializable(typeof(MemoryScopeAccess))]
[JsonSerializable(typeof(MemoryKind))]
[JsonSerializable(typeof(MemoryItem))]
[JsonSerializable(typeof(MemoryItem[]))]
[JsonSerializable(typeof(MemorySearchQuery))]
[JsonSerializable(typeof(MemorySearchResult))]
[JsonSerializable(typeof(MemorySearchResult[]))]
[JsonSerializable(typeof(MemoryItemUpserted))]
[JsonSerializable(typeof(MemoryItemForgotten))]
[JsonSerializable(typeof(WorkingNoteUpdated))]
public sealed partial class MemoryContractsJsonContext : JsonSerializerContext;
