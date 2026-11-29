using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Flows;

namespace IntoChat.OS.Apps.Ino;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(InoCard))]
[JsonSerializable(typeof(InoEngineerRunSummary))]
[JsonSerializable(typeof(InoCreateSquad))]
[JsonSerializable(typeof(InoOpenSquadPlan))]
[JsonSerializable(typeof(InoAddSquadTask))]
[JsonSerializable(typeof(InoMoveSquadTask))]
[JsonSerializable(typeof(InoToggleSquadTask))]
[JsonSerializable(typeof(InoChatAboutChoice))]
[JsonSerializable(typeof(InoEngineerCandidate))]
[JsonSerializable(typeof(InoDrawerArtifact))]
[JsonSerializable(typeof(InoAppState))]
[JsonSerializable(typeof(InoOpenDrawer))]
[JsonSerializable(typeof(InoApproveEngineerPr))]
[JsonSerializable(typeof(InoToggleSidebar))]
[JsonSerializable(typeof(InoToggleNewMenu))]
[JsonSerializable(typeof(InoToggleHistory))]
[JsonSerializable(typeof(InoToggleFavourite))]
[JsonSerializable(typeof(InoTogglePin))]
[JsonSerializable(typeof(InoSetFolder))]
[JsonSerializable(typeof(InoArchiveThread))]
[JsonSerializable(typeof(InoRestoreThread))]
[JsonSerializable(typeof(InoClearToday))]
[JsonSerializable(typeof(InoCreateRoom))]
[JsonSerializable(typeof(InoOpenPinnedApps))]
[JsonSerializable(typeof(CodeOrchestrationView))]
internal sealed partial class InoJson : JsonSerializerContext;
